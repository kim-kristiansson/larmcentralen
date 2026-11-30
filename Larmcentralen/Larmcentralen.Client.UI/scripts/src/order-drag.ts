// Reordering a Kontaktordning by dragging the ⠿ handle, with pointer events (mouse, pen and touch alike).
// HTML5 drag and drop is not used: in the app's WebView2 it never reached Blazor's drop handler reliably.
// The list only says where a row was dropped; Blazor moves it and saves.

/** What Blazor gets told: the row at `from` was dropped so that it ends up at `to` (0-based). */
export interface DropTarget {
  invokeMethodAsync(method: "DropFromScript", from: number, to: number): Promise<unknown>;
}

/**
 * The gap the pointer is over: 0 is above the first row, `mids.length` below the last.
 * `mids` are the rows' vertical middles, top to bottom.
 */
export function slotAt(mids: readonly number[], y: number): number {
  let slot = 0;
  while (slot < mids.length && y > (mids[slot] ?? Infinity)) slot++;
  return slot;
}

/** Where a row moved from `from` into gap `slot` ends up. Dropping it next to itself leaves it where it was. */
export function targetIndex(from: number, slot: number): number {
  return slot > from ? slot - 1 : slot;
}

const startDistance = 4;
const edge = 40;
const scrollStep = 10;

function scrollParent(el: HTMLElement): HTMLElement | null {
  for (let p = el.parentElement; p; p = p.parentElement) {
    const style = getComputedStyle(p);
    if (/(auto|scroll)/.test(style.overflowY) && p.scrollHeight > p.clientHeight) return p;
  }
  return document.scrollingElement as HTMLElement | null;
}

/** Blazor's scoped CSS matches on the component's b-… attribute: elements made here get the list's. */
function scoped<T extends HTMLElement>(el: T, from: HTMLElement): T {
  for (const attr of Array.from(from.attributes)) if (attr.name.startsWith("b-")) el.setAttribute(attr.name, "");
  return el;
}

interface Drag {
  pointerId: number;
  handle: HTMLElement;
  row: HTMLElement;
  from: number;
  startY: number;
  lastY: number;
  started: boolean;
  slot: number;
  scroller: HTMLElement | null;
  host: HTMLElement | null;
  line: HTMLElement | null;
  /** Row middles and tops, and the last row's bottom, measured once, relative to the list's top. */
  mids: number[];
  tops: number[];
  bottom: number;
  /** Where the list's top was on screen when the drag started (the page may scroll during it). */
  listTop: number;
}

/**
 * Watches one list. Kept light for a slow PC: rows are measured once when a drag starts, each pointer move only
 * sets where the copy and the line are drawn (transforms, at most once per frame), and nothing is put inside the
 * list Blazor draws: the lifted copy and the line live in <body> while dragging. Blazor hears of it once, on drop.
 */
export function attach(list: HTMLElement, target: DropTarget): { dispose: () => void } {
  let drag: Drag | null = null;
  let frame = 0;

  const rows = (): HTMLElement[] => Array.from(list.querySelectorAll<HTMLElement>(":scope > [data-order-row]"));

  const begin = (d: Drag): void => {
    // All measuring happens here, once.
    const listBox = list.getBoundingClientRect();
    const boxes = rows().map((r) => r.getBoundingClientRect());
    d.listTop = listBox.top;
    d.tops = boxes.map((b) => b.top - listBox.top);
    d.mids = boxes.map((b) => b.top - listBox.top + b.height / 2);
    d.bottom = (boxes[boxes.length - 1]?.bottom ?? listBox.bottom) - listBox.top;
    const rowBox = boxes[d.from] ?? d.row.getBoundingClientRect();
    const editor = list.closest<HTMLElement>(".order");
    const editorBox = editor?.getBoundingClientRect() ?? rowBox;

    // The copy sits in a host with the editor's class, so it is laid out (container query included) like the list.
    const host = scoped(document.createElement("div"), list);
    host.className = "order order-ghost-host";
    host.setAttribute("aria-hidden", "true");
    Object.assign(host.style, {
      position: "fixed", left: `${editorBox.left}px`, top: `${rowBox.top}px`, width: `${editorBox.width}px`,
      margin: "0", padding: "0", zIndex: "1000", pointerEvents: "none", willChange: "transform",
    });
    const ghost = d.row.cloneNode(true) as HTMLElement;
    ghost.classList.add("order-ghost");
    ghost.removeAttribute("data-order-row");
    Object.assign(ghost.style, { marginLeft: `${rowBox.left - editorBox.left}px`, width: `${rowBox.width}px` });
    host.appendChild(ghost);

    const line = scoped(document.createElement("div"), list);
    line.className = "order-drop-line";
    line.setAttribute("aria-hidden", "true");
    line.hidden = true;
    Object.assign(line.style, {
      position: "fixed", left: `${listBox.left}px`, top: `${listBox.top}px`, width: `${listBox.width}px`, willChange: "transform",
    });
    document.body.append(host, line);
    d.row.classList.add("drag-source");
    list.classList.add("is-dragging");
    d.host = host;
    d.line = line;
    d.started = true;
  };

  /** One frame: one read (where the list is now, as the page may scroll), then writes only. */
  const draw = (): void => {
    frame = 0;
    const d = drag;
    if (!d?.started || !d.host || !d.line) return;
    const listTop = list.getBoundingClientRect().top;
    d.slot = slotAt(d.mids, d.lastY - listTop);
    const lineY = d.slot < d.tops.length ? d.tops[d.slot]! : d.bottom;
    d.host.style.transform = `translate3d(0, ${d.lastY - d.startY}px, 0)`;
    d.line.style.transform = `translate3d(0, ${listTop - d.listTop + lineY - 1.5}px, 0)`;
    d.line.hidden = targetIndex(d.from, d.slot) === d.from;

    // Near the scroll box's edge: scroll a little, and keep going while the pointer stays there.
    if (d.scroller) {
      const box = d.scroller === document.scrollingElement ? { top: 0, bottom: window.innerHeight } : d.scroller.getBoundingClientRect();
      const step = d.lastY < box.top + edge ? -scrollStep : d.lastY > box.bottom - edge ? scrollStep : 0;
      if (step !== 0) {
        d.scroller.scrollBy(0, step);
        frame = requestAnimationFrame(draw);
      }
    }
  };

  const schedule = (): void => {
    if (frame === 0) frame = requestAnimationFrame(draw);
  };

  const end = (drop: boolean): void => {
    const d = drag;
    if (!d) return;
    drag = null;
    if (frame !== 0) cancelAnimationFrame(frame);
    frame = 0;
    d.host?.remove();
    d.line?.remove();
    d.row.classList.remove("drag-source");
    list.classList.remove("is-dragging");
    if (d.handle.hasPointerCapture(d.pointerId)) d.handle.releasePointerCapture(d.pointerId);
    document.removeEventListener("keydown", onKey, true);
    if (!drop || !d.started) return;
    const to = targetIndex(d.from, d.slot);
    if (to !== d.from) void target.invokeMethodAsync("DropFromScript", d.from, to);
  };

  const onKey = (e: KeyboardEvent): void => {
    if (e.key === "Escape" && drag) {
      e.preventDefault();
      e.stopPropagation();
      end(false);
    }
  };

  const onDown = (e: PointerEvent): void => {
    if (e.button !== 0 || drag) return;
    const handle = (e.target as Element | null)?.closest<HTMLElement>("[data-drag-handle]");
    if (!handle || !list.contains(handle) || handle.matches(":disabled")) return;
    const row = handle.closest<HTMLElement>("[data-order-row]");
    if (!row) return;
    const from = rows().indexOf(row);
    if (from < 0) return;
    e.preventDefault();
    handle.setPointerCapture(e.pointerId);
    drag = {
      pointerId: e.pointerId, handle, row, from, startY: e.clientY, lastY: e.clientY, started: false, slot: from,
      scroller: scrollParent(list), host: null, line: null, mids: [], tops: [], bottom: 0, listTop: 0,
    };
    document.addEventListener("keydown", onKey, true);
  };

  const onMove = (e: PointerEvent): void => {
    const d = drag;
    if (!d || e.pointerId !== d.pointerId) return;
    d.lastY = e.clientY;
    if (!d.started) {
      if (Math.abs(e.clientY - d.startY) < startDistance) return;
      begin(d);
    }
    schedule();
  };

  const onUp = (e: PointerEvent): void => {
    if (drag && e.pointerId === drag.pointerId) {
      // A move still waiting for its frame decides the slot first.
      if (frame !== 0) { cancelAnimationFrame(frame); draw(); }
      end(true);
    }
  };
  const onCancel = (e: PointerEvent): void => {
    if (drag && e.pointerId === drag.pointerId) end(false);
  };

  // A press on the handle must not start the browser's own drag (of the button, its icon or a text selection): in
  // the app's window that drag takes over the mouse until it is let go, so the page gets no moves at all and the
  // list looks frozen. preventDefault on pointerdown does not stop it; it takes mousedown and dragstart.
  const onMouseDown = (e: MouseEvent): void => {
    if ((e.target as Element | null)?.closest("[data-drag-handle]")) e.preventDefault();
  };
  const onDragStart = (e: DragEvent): void => e.preventDefault();
  list.addEventListener("pointerdown", onDown);
  list.addEventListener("pointermove", onMove);
  list.addEventListener("pointerup", onUp);
  list.addEventListener("pointercancel", onCancel);
  list.addEventListener("mousedown", onMouseDown);
  list.addEventListener("dragstart", onDragStart);
  // Says the list can be dragged (the app's own checks wait for it).
  list.setAttribute("data-drag-ready", "");
  return {
    dispose: () => {
      end(false);
      list.removeAttribute("data-drag-ready");
      list.removeEventListener("pointerdown", onDown);
      list.removeEventListener("pointermove", onMove);
      list.removeEventListener("pointerup", onUp);
      list.removeEventListener("pointercancel", onCancel);
      list.removeEventListener("mousedown", onMouseDown);
      list.removeEventListener("dragstart", onDragStart);
    },
  };
}
