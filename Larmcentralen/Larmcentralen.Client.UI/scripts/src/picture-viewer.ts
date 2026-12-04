// Pictures in the text, on every page: a click on one opens it large, and one that isn't on this device yet says so and
// is tried again. Loaded once by PictureViewer.razor.

const RETRY_MS = 15_000;

export function start(dialog: HTMLDialogElement): { dispose: () => void } {
  const large = dialog.querySelector("img")!;
  const text = dialog.querySelector<HTMLElement>(".viewer-text")!;

  const onClick = (e: MouseEvent): void => {
    const target = e.target as Element;
    if (dialog.contains(target)) {
      dialog.close();
      return;
    }
    const img = target.closest(".picture-open")?.querySelector("img");
    if (!img) return;
    // alt is "Bild" when there is no Bildtext.
    const caption = img.closest(".picture")?.querySelector(".picture-text")?.textContent ?? "";
    large.src = img.src;
    large.alt = img.alt;
    text.textContent = caption;
    text.hidden = !caption;
    dialog.showModal();
  };

  const missing = (img: HTMLImageElement): void => {
    const picture = img.closest(".picture");
    if (!picture) return;
    picture.classList.add("is-missing");
    const src = img.src;
    setTimeout(() => {
      // Another address each time, or the WebView answers with the failed one.
      if (img.isConnected && img.src === src) img.src = `${src.split("?")[0]}?n=${Date.now()}`;
    }, RETRY_MS);
  };
  // These two don't bubble, so they are caught on the way down.
  const onError = (e: Event): void => {
    if (e.target instanceof HTMLImageElement) missing(e.target);
  };
  const onLoad = (e: Event): void => {
    if (e.target instanceof HTMLImageElement) e.target.closest(".picture")?.classList.remove("is-missing");
  };

  document.addEventListener("click", onClick);
  document.addEventListener("error", onError, true);
  document.addEventListener("load", onLoad, true);
  // Pictures that failed before this was loaded.
  for (const img of document.querySelectorAll<HTMLImageElement>(".picture img")) if (img.complete && img.naturalWidth === 0) missing(img);

  return {
    dispose: () => {
      document.removeEventListener("click", onClick);
      document.removeEventListener("error", onError, true);
      document.removeEventListener("load", onLoad, true);
    },
  };
}

export const stop = (handle: { dispose: () => void }): void => handle.dispose();
