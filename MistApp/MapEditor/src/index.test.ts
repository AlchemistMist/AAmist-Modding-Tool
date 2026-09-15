// Smoke tests for map editor helpers - no browser or WebGL needed.
// Author: AAmistAI

import { describe, it, expect } from "vitest";
import { appTitle, canvasSize } from "./index";

describe("appTitle", () => {
  it("returns the expected title string", () => {
    expect(appTitle()).toBe("Mist Map Editor");
  });
});

describe("canvasSize", () => {
  it("passes through positive dimensions", () => {
    const result = canvasSize(1920, 1080);
    expect(result).toEqual({ width: 1920, height: 1080 });
  });

  it("clamps zero or negative dimensions to 1", () => {
    expect(canvasSize(0, -5)).toEqual({ width: 1, height: 1 });
  });
});
