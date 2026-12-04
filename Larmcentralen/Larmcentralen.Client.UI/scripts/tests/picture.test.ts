// Pictures in the editor: where they land in the text, and what becomes of them in the Markdown. Shrinking needs a real
// browser (canvas), so only its rules are tested here.
import { test, before } from "node:test";
import assert from "node:assert/strict";
import { JSDOM } from "jsdom";

type Setup = typeof import("../src/editor-setup");
type Picture = typeof import("../src/picture");
type Core = typeof import("@milkdown/kit/core");
type State = typeof import("@milkdown/kit/prose/state");
let setup: Setup;
let picture: Picture;
let core: Core;
let state: State;

const SRC = "bilder/0123456789abcdef0123456789abcdef.jpg";
const OTHER = "bilder/fedcba9876543210fedcba9876543210.png";

before(async () => {
  const { window } = new JSDOM("<!doctype html><html><body></body></html>", { pretendToBeVisual: true });
  const own = new Set(["window", "document", "navigator", "getComputedStyle", "requestAnimationFrame", "cancelAnimationFrame", "Event", "CustomEvent", "EventTarget"]);
  const win = window as unknown as Record<string, unknown>;
  for (const name of [...Object.getOwnPropertyNames(window), "addEventListener", "removeEventListener", "dispatchEvent"]) {
    if (name in globalThis && !own.has(name) && !name.endsWith("Listener") && name !== "dispatchEvent") continue;
    let value: unknown;
    try {
      value = name === "window" ? window : win[name];
    } catch {
      continue;
    }
    Object.defineProperty(globalThis, name, {
      value: typeof value === "function" && !/^[A-Z]/.test(name) ? (value as (...a: unknown[]) => unknown).bind(window) : value,
      configurable: true,
      writable: true,
    });
  }
  setup = await import("../src/editor-setup");
  picture = await import("../src/picture");
  core = await import("@milkdown/kit/core");
  state = await import("@milkdown/kit/prose/state");
});

/** Opens the text with the cursor at the end of the word, does something, and gives the Markdown. */
async function edit(markdown: string, at: string | null, act: (view: import("@milkdown/kit/prose/view").EditorView) => void): Promise<string> {
  const root = document.createElement("div");
  document.body.append(root);
  const bar = document.createElement("span");
  bar.innerHTML = '<input type="text"><button data-picture="replace"></button><button data-picture="remove"></button>';
  const editor = await setup.createEditor(root, markdown, { pictures: { bar, missing: "Saknas", hint: "Skriv", replace: () => {} } });
  const view = editor.ctx.get(core.editorViewCtx);
  if (at !== null) {
    let pos = -1;
    view.state.doc.descendants((node, p) => {
      if (node.isText && node.text!.includes(at)) pos = p + node.text!.indexOf(at) + at.length;
    });
    assert.notEqual(pos, -1, `"${at}" is in the text`);
    view.dispatch(view.state.tr.setSelection(state.TextSelection.create(view.state.doc, pos)));
  }
  act(view);
  const out = setup.markdownOf(editor);
  await editor.destroy();
  root.remove();
  return out;
}

const insert = (view: import("@milkdown/kit/prose/view").EditorView): void => view.dispatch(picture.insertPicture(view.state, SRC));
const pictureAt = (view: import("@milkdown/kit/prose/view").EditorView): number => {
  let pos = -1;
  view.state.doc.descendants((node, p) => {
    if (node.type.name === "image") pos = p;
  });
  return pos;
};

test("a picture lands under the step the cursor is in, and the numbering goes on", async () => {
  assert.equal(await edit("1. Öppna skåpet\n2. Stäng skåpet", "Öppna", insert), `1. Öppna skåpet\n\n   ![](${SRC})\n2. Stäng skåpet`);
});

test("a picture lands below a paragraph, in an empty document, in a box and below a table", async () => {
  assert.equal(await edit("Ett\n\nTvå", "Ett", insert), `Ett\n\n![](${SRC})\n\nTvå`);
  assert.equal(await edit("", null, insert), `![](${SRC})`);
  assert.equal(await edit("> [!WARNING]\n> Het yta", "Het", insert), `> [!WARNING]\n> Het yta\n>\n> ![](${SRC})`);
  assert.match(await edit("| A | B |\n| - | - |\n| Ett | Två |\n\nSlut", "Ett", insert), /\|\n\n!\[\]\(bilder\/\w+\.jpg\)\n\nSlut$/);
});

test("a text with pictures is unchanged by a save, also with odd characters in the Bildtext", async () => {
  for (const md of [`1. Öppna\n\n   ![Skåpet till höger](${SRC})\n2. Stäng`, `![a \\[1] & "b" \\*c\\*](${SRC})`]) {
    const once = await edit(md, null, () => {});
    assert.equal(await edit(once, null, () => {}), once);
    assert.ok(once.includes(SRC));
  }
});

test("two pictures after each other, and text after a picture", async () => {
  const md = await edit("1. Öppna", "Öppna", (view) => {
    insert(view);
    view.dispatch(picture.insertPicture(view.state, OTHER));
  });
  assert.equal(md, `1. Öppna\n\n   ![](${SRC})\n\n   ![](${OTHER})`);
});

test("removing takes the picture's own paragraph, replacing keeps the Bildtext", async () => {
  const md = `1. Öppna\n\n   ![Skåp](${SRC})\n2. Stäng`;
  assert.equal(await edit(md, null, (v) => v.dispatch(picture.removePicture(v.state, pictureAt(v)))), "1. Öppna\n2. Stäng");
  assert.equal(await edit(`![Skåp](${SRC})`, null, (v) => v.dispatch(picture.removePicture(v.state, pictureAt(v)))), "");
  assert.equal(await edit(`Se ![Skåp](${SRC}) här`, null, (v) => v.dispatch(picture.removePicture(v.state, pictureAt(v)))), "Se  här");
  assert.equal(await edit(md, null, (v) => v.dispatch(picture.replacePicture(v.state, pictureAt(v), OTHER))), md.replace(SRC, OTHER));
});

test("a selected picture has the bar, and what is written there becomes the Bildtext", async () => {
  const md = await edit(`![](${SRC})`, null, (view) => {
    assert.equal(view.dom.querySelector(".picture-text")?.textContent, "Skriv");
    assert.equal(view.dom.querySelector("input"), null);
    view.dispatch(view.state.tr.setSelection(state.NodeSelection.create(view.state.doc, pictureAt(view))));
    const input = view.dom.querySelector("input")!;
    for (const text of ["S", "Sk", "Skåp"]) {
      input.value = text;
      input.dispatchEvent(new Event("input", { bubbles: true }));
      assert.equal(view.dom.querySelector("input"), input, "the same field while writing");
    }
    assert.equal(view.dom.querySelector(".picture-text")?.textContent, "Skåp");
    input.dispatchEvent(new KeyboardEvent("keydown", { key: "Enter", bubbles: true, cancelable: true }));
    assert.equal(view.dom.querySelector("input"), null, "Enter closes the bar");
  });
  assert.equal(md, `![Skåp](${SRC})`);
});

test("only our own addresses are pictures; they count towards the limit", async () => {
  assert.ok(picture.isOwnPicture(SRC));
  for (const url of ["https://example.com/a.png", "bilder/a.png", "bilder/../x.png", `/${SRC}`, SRC + "?x"]) assert.equal(picture.isOwnPicture(url), false, url);
  await edit(`![](${SRC})\n\n![](https://example.com/a.png)`, null, (v) => assert.equal(picture.countPictures(v.state.doc), 1));
});

test("the size to save and the files that are taken", () => {
  assert.deepEqual(picture.fit(4032, 3024), { width: 1600, height: 1200 });
  assert.deepEqual(picture.fit(3024, 4032), { width: 1200, height: 1600 });
  assert.deepEqual(picture.fit(800, 600), { width: 800, height: 600 });
  assert.deepEqual(picture.fit(10000, 1), { width: 1600, height: 1 });
  const problem = (type: string, size: number): string | null => {
    try {
      picture.checkFile({ type, size });
      return null;
    } catch (e) {
      return (e as InstanceType<Picture["PictureError"]>).problem;
    }
  };
  assert.equal(problem("image/jpeg", 5_000_000), null);
  assert.equal(problem("image/heic", 5_000_000), "type");
  assert.equal(problem("", 5_000_000), "type");
  assert.equal(problem("image/png", 30_000_000), "size");
});

test("text with a picture of itself, as from Excel, is pasted as text", () => {
  const data = (files: unknown[], text: string) => ({ files, getData: () => text }) as unknown as DataTransfer;
  assert.equal(picture.pastedFiles(data([{}], "A\tB")), null);
  assert.equal(picture.pastedFiles(data([], "")), null);
  assert.equal(picture.pastedFiles(data([{}], ""))?.length, 1);
});
