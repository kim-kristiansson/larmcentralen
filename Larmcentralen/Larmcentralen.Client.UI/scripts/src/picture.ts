// Pictures in the editor: shrinking a file, putting it in the text, and how it looks there with its Bildtext and buttons.
// The files themselves are kept by the app (PictureStore in C#); the text only has "bilder/<name>".
import { NodeSelection, TextSelection, type EditorState, type Transaction } from "@milkdown/kit/prose/state";
import type { Node as ProseNode } from "@milkdown/kit/prose/model";
import type { EditorView, NodeView } from "@milkdown/kit/prose/view";

export const PICTURE_PREFIX = "bilder/";
/** Mirrors PictureStore.NameInUrl in C#. */
export const isOwnPicture = (url: string): boolean => /^bilder\/[0-9a-f]{32}\.(?:jpg|png)$/.test(url);

/** Which message to show; the texts are in MarkdownEditor.razor. */
export type PictureProblem = "type" | "size" | "broken" | "many" | "failed" | "notallowed";
export class PictureError extends Error {
  readonly problem: PictureProblem;
  constructor(problem: PictureProblem) {
    super(problem);
    this.problem = problem;
  }
}

const MAX_ORIGINAL = 25 * 1024 * 1024;
const MAX_SIDE = 1600;
/** A screenshot stays a PNG (sharp text) while it is this small. */
const MAX_PNG = 600 * 1024;
const MAX_SAVED = 2 * 1024 * 1024;
export const MAX_PICTURES = 20;

/** The size a picture is saved in: never enlarged, the longest side at most 1600 pixels. */
export function fit(width: number, height: number): { width: number; height: number } {
  const scale = Math.min(1, MAX_SIDE / Math.max(width, height));
  return { width: Math.max(1, Math.round(width * scale)), height: Math.max(1, Math.round(height * scale)) };
}

export function checkFile(file: { type: string; size: number }): void {
  if (!["image/jpeg", "image/png", "image/webp"].includes(file.type)) throw new PictureError("type");
  if (file.size > MAX_ORIGINAL) throw new PictureError("size");
}

/** The picture as a JPG or PNG to save. Drawing it anew also leaves out what was hidden in the file, such as the position. */
export async function shrink(file: File): Promise<Uint8Array> {
  checkFile(file);
  let bitmap: ImageBitmap;
  try {
    bitmap = await createImageBitmap(file);
  } catch {
    throw new PictureError("broken");
  }
  const canvas = document.createElement("canvas");
  Object.assign(canvas, fit(bitmap.width, bitmap.height));
  const draw = (background: boolean): void => {
    const context = canvas.getContext("2d");
    if (!context) throw new PictureError("failed");
    context.imageSmoothingQuality = "high";
    if (background) {
      // A JPG has no transparency: what was see-through becomes white, not black.
      context.fillStyle = "#fff";
      context.fillRect(0, 0, canvas.width, canvas.height);
    }
    context.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
  };
  const encode = (type: string, quality?: number): Promise<Blob | null> => new Promise((done) => canvas.toBlob(done, type, quality));
  try {
    if (file.type === "image/png") {
      draw(false);
      const png = await encode("image/png");
      if (png && png.size <= MAX_PNG) return new Uint8Array(await png.arrayBuffer());
    }
    draw(true);
    for (const quality of [0.82, 0.6]) {
      const jpg = await encode("image/jpeg", quality);
      if (jpg && jpg.size <= MAX_SAVED) return new Uint8Array(await jpg.arrayBuffer());
    }
    throw new PictureError("size");
  } finally {
    bitmap.close();
  }
}

/**
 * The files to add when something is pasted, or null to paste as usual. Word and Excel put a picture of the text beside
 * the text itself: then the text is what was meant.
 */
export function pastedFiles(data: DataTransfer | null): File[] | null {
  if (!data || data.files.length === 0 || data.getData("text/plain").trim() !== "") return null;
  return Array.from(data.files);
}

export function countPictures(doc: ProseNode): number {
  let count = 0;
  doc.descendants((node) => {
    if (node.type.name === "image" && isOwnPicture(String(node.attrs["src"] ?? ""))) count++;
  });
  return count;
}

/**
 * Where a picture goes for a position in the text: in its own paragraph under the paragraph there, so it stays in the same
 * step of a list. An empty paragraph is used as it is. Never inside a table or a code block: below it instead.
 */
export function pictureSpot(doc: ProseNode, pos: number): { pos: number; inEmpty: boolean } {
  const $pos = doc.resolve(pos);
  for (let depth = 1; depth <= $pos.depth; depth++)
    if ($pos.node(depth).type.name === "table") return { pos: $pos.after(depth), inEmpty: false };
  if (!$pos.parent.isTextblock) return { pos: $pos.depth === 0 ? doc.content.size : $pos.after(1), inEmpty: false };
  if ($pos.parent.type.name === "paragraph" && $pos.parent.content.size === 0) return { pos: $pos.pos, inEmpty: true };
  return { pos: $pos.after(), inEmpty: false };
}

/** Puts the picture at the selection, with the cursor after it so Enter goes on with the next step. */
export function insertPicture(state: EditorState, src: string): Transaction {
  const image = state.schema.nodes["image"]!.create({ src, alt: "", title: "" });
  const spot = pictureSpot(state.doc, state.selection.from);
  const tr = state.tr.insert(spot.pos, spot.inEmpty ? image : state.schema.nodes["paragraph"]!.create(null, image));
  const after = spot.pos + (spot.inEmpty ? 1 : 2);
  return tr.setSelection(TextSelection.create(tr.doc, after)).scrollIntoView();
}

/** Another file in the same place; the Bildtext stays. */
export function replacePicture(state: EditorState, pos: number, src: string): Transaction {
  const node = state.doc.nodeAt(pos)!;
  const tr = state.tr.setNodeMarkup(pos, undefined, { ...node.attrs, src });
  return tr.setSelection(NodeSelection.create(tr.doc, pos));
}

export function removePicture(state: EditorState, pos: number): Transaction {
  const $pos = state.doc.resolve(pos);
  // Its own paragraph goes too, unless it is the first one in the list item, box or document.
  const alone = $pos.parent.childCount === 1 && $pos.depth > 0 && $pos.index(-1) > 0;
  const from = alone ? $pos.before() : pos;
  const tr = state.tr.delete(from, alone ? $pos.after() : pos + 1);
  return tr.setSelection(TextSelection.near(tr.doc.resolve(from), -1)).scrollIntoView();
}

/** What the Razor component gives the editor: its texts, and what happens on "Byt bild". */
export interface PictureUi {
  /** Copied under the picture while it is selected: an input and buttons with data-picture="replace|remove". */
  bar: HTMLElement;
  /** Shown when the file isn't on this device yet. */
  missing: string;
  /** Shown instead of a Bildtext that isn't written yet. */
  hint: string;
  replace: () => void;
}

/** One of our own pictures in the editor. */
export function pictureView(initial: ProseNode, view: EditorView, getPos: () => number | undefined, ui: PictureUi | undefined): NodeView {
  let node = initial;
  const dom = document.createElement("span");
  dom.className = "picture md-picture";
  const img = document.createElement("img");
  const missing = document.createElement("span");
  missing.className = "picture-missing";
  missing.textContent = ui?.missing ?? "";
  const caption = document.createElement("span");
  caption.className = "picture-text";
  dom.append(img, missing, caption);
  let bar: HTMLElement | null = null;
  let input: HTMLInputElement | null = null;

  const show = (): void => {
    const src = String(node.attrs["src"]);
    const alt = String(node.attrs["alt"] ?? "");
    if (dom.dataset["src"] !== src) {
      dom.dataset["src"] = src;
      dom.classList.remove("is-missing");
      img.src = src;
    }
    img.alt = alt;
    caption.textContent = alt || (ui?.hint ?? "");
    caption.classList.toggle("is-hint", !alt);
    if (input && input.value !== alt) input.value = alt;
  };

  const leave = (after: boolean): void => {
    const pos = getPos();
    if (after && pos !== undefined) view.dispatch(view.state.tr.setSelection(TextSelection.create(view.state.doc, pos + 1)));
    view.focus();
  };

  const openBar = (): void => {
    if (!ui || bar) return;
    bar = ui.bar.cloneNode(true) as HTMLElement;
    bar.hidden = false;
    input = bar.querySelector("input");
    if (input) {
      input.value = String(node.attrs["alt"] ?? "");
      input.addEventListener("input", () => {
        const pos = getPos();
        if (pos === undefined || !input) return;
        const tr = view.state.tr.setNodeMarkup(pos, undefined, { ...node.attrs, alt: input.value });
        view.dispatch(tr.setSelection(NodeSelection.create(tr.doc, pos)));
      });
      input.addEventListener("keydown", (e) => {
        if (e.key !== "Enter" && e.key !== "Escape") return;
        // Enter must not send the whole form.
        e.preventDefault();
        leave(e.key === "Enter");
      });
    }
    bar.addEventListener("dragstart", (e) => e.preventDefault());
    bar.addEventListener("click", (e) => {
      const action = (e.target as Element).closest<HTMLElement>("[data-picture]")?.dataset["picture"];
      const pos = getPos();
      if (action === "replace") ui.replace();
      else if (action === "remove" && pos !== undefined) {
        view.dispatch(removePicture(view.state, pos));
        view.focus();
      }
    });
    dom.append(bar);
  };

  show();
  return {
    dom,
    update: (next) => {
      if (next.type !== node.type || !isOwnPicture(String(next.attrs["src"] ?? ""))) return false;
      node = next;
      show();
      return true;
    },
    selectNode: () => {
      dom.classList.add("ProseMirror-selectednode");
      openBar();
    },
    deselectNode: () => {
      dom.classList.remove("ProseMirror-selectednode");
      bar?.remove();
      bar = input = null;
    },
    stopEvent: (e) => bar !== null && e.target instanceof Node && bar.contains(e.target),
    ignoreMutation: () => true,
  };
}
