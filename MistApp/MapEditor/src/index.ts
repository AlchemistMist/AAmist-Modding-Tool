// Map Editor - Mist Modding Tool
// Bare Pixi canvas initialization stub. The real viewport, layer registry,
// and WebView2 bridge will be ported from v1 in a later PRD.
// Author: AAmistAI

import { Application } from "pixi.js";

/** Returns the app title shown in the document. */
export function appTitle(): string {
  return "Mist Map Editor";
}

/** Computes canvas dimensions from the window size. */
export function canvasSize(
  width: number,
  height: number
): { width: number; height: number } {
  return { width: Math.max(1, width), height: Math.max(1, height) };
}

async function main(): Promise<void> {
  const app = new Application();
  await app.init({
    background: 0x1a1a1a,
    resizeTo: window,
    antialias: true,
  });
  document.body.appendChild(app.canvas as HTMLCanvasElement);
  document.title = appTitle();
  console.log("Viewport ready");
}

main().catch((err) => console.error("Map editor init failed:", err));
