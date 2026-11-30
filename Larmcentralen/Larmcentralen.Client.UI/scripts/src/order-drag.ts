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

function scrollParent(el: HTMLElement): HTMLElement | null {
  for (let p = el.parentElement; p; p = p.parentElement) {
    const style = getComputedStyle(p);
    if (/(auto|scroll)/.test(style.overflowY) && p.scrollHeight > p.clientHeight) return p;
  }
  return document.scrollingElement as HTMLElement | null;
}

export function attach(list: HTMLElement, target: DropTarget): { dispose: () => void } {
  let drag: {
    pointerId: number; handle: HTMLElement; row: HTMLElement; from: number; startY: number; startTop: number;
    started: boolean; ghost: HTMLElement | null; line: HTMLElement | null; slot: number; scroller: HTMLElement | null; lastY: number;
  } | null = null;
  let scrollTimer = 0;

  const rows = (): HTMLElement[] => Array.from(list.querySelectorAll<HTMLElement>(":scope > [data-order-row]"));

  const begin = (): void => {
    if (!drag) return;
    const rect = drag.row.getBoundingClientRect();
    const ghost = drag.row.cloneNode(true) as HTMLElement;
    ghost.classList.add("order-ghost");
    ghost.removeAttribute("data-order-row");
    ghost.setAttribute("aria-hidden", "true");
    Object.assign(ghost.style, { position: "fixed", left: `${rect.left}px`, top: `${rect.top}px`, width: `${rect.width}px`, margin: "0", zIndex: "1000", pointerEvents: "none" });
    list.appendChild(ghost);
    const line = document.createElement("div");
    line.className = "order-drop-line";
    line.setAttribute("aria-hidden", "true");
    // Blazor's scoped CSS matches on the component's b-… attribute: give the new element the list's.
    for (const attr of Array.from(list.attributes)) if (attr.name.startsWith("b-")) line.setAttribute(attr.name, "");
    list.appendChild(line);
    drag.row.classList.add("drag-source");
    list.classList.add("is-dragging");
    drag.ghost = ghost;
    drag.line = line;
    drag.started = true;
  };

  const place = (y: number): void => {
    if (!drag?.ghost || !drag.line) return;
    drag.lastY = y;
    drag.ghost.style.top = `${drag.startTop + (y - drag.startY)}px`;
    const all = rows();
    const mids = all.map((r) => { const b = r.getBoundingClientRect(); return b.top + b.height / 2; });
    drag.slot = slotAt(mids, y);
    const listTop = list.getBoundingClientRect().top;
    const lineY = drag.slot < all.length
      ? all[drag.slot]!.getBoundingClientRect().top
      : all[all.length - 1]!.getBoundingClientRect().bottom;
    drag.line.style.top = `${lineY - listTop - 1.5}px`;
    // A drop that leaves the row where it is shows no line.
    drag.line.hidden = targetIndex(drag.from, drag.slot) === drag.from;
  };

  const autoScroll = (): void => {
    if (!drag?.started || !drag.scroller) return;
    const box = drag.scroller === document.scrollingElement
      ? { top: 0, bottom: window.innerHeight }
      : drag.scroller.getBoundingClientRect();
    const dy = drag.lastY < box.top + edge ? -8 : drag.lastY > box.bottom - edge ? 8 : 0;
    if (dy !== 0) {
      drag.scroller.scrollBy(0, dy);
      place(drag.lastY);
    }
    scrollTimer = window.setTimeout(autoScroll, 16);
  };

  const end = (drop: boolean): void => {
    if (!drag) return;
    const { from, slot, started, handle, pointerId } = drag;
    window.clearTimeout(scrollTimer);
    drag.ghost?.remove();
    drag.line?.remove();
    drag.row.classList.remove("drag-source");
    list.classList.remove("is-dragging");
    if (handle.hasPointerCapture(pointerId)) handle.releasePointerCapture(pointerId);
    drag = null;
    document.removeEventListener("keydown", onKey, true);
    if (!drop || !started) return;
    const to = targetIndex(from, slot);
    if (to !== from) void target.invokeMethodAsync("DropFromScript", from, to);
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
      pointerId: e.pointerId, handle, row, from, startY: e.clientY, startTop: row.getBoundingClientRect().top,
      started: false, ghost: null, line: null, slot: from, scroller: scrollParent(list), lastY: e.clientY,
    };
    document.addEventListener("keydown", onKey, true);
  };

  const onMove = (e: PointerEvent): void => {
    if (!drag || e.pointerId !== drag.pointerId) return;
    if (!drag.started) {
      if (Math.abs(e.clientY - drag.startY) < startDistance) return;
      begin();
      autoScroll();
    }
    place(e.clientY);
  };

  const onUp = (e: PointerEvent): void => {
    if (drag && e.pointerId === drag.pointerId) end(true);
  };
  const onCancel = (e: PointerEvent): void => {
    if (drag && e.pointerId === drag.pointerId) end(false);
  };

  list.addEventListener("pointerdown", onDown);
  // Says the list can be dragged (the app's own checks wait for it).
  list.setAttribute("data-drag-ready", "");
  list.addEventListener("pointermove", onMove);
  list.addEventListener("pointerup", onUp);
  list.addEventListener("pointercancel", onCancel);
  return {
    dispose: () => {
      end(false);
      list.removeAttribute("data-drag-ready");
      list.removeEventListener("pointerdown", onDown);
      list.removeEventListener("pointermove", onMove);
      list.removeEventListener("pointerup", onUp);
      list.removeEventListener("pointercancel", onCancel);
    },
  };
}
