// Tests for order-drag.ts, run with `npm test`: where a dragged Kontaktordning row lands.
import { test } from "node:test";
import assert from "node:assert/strict";
import { slotAt, targetIndex } from "../src/order-drag";

// Four rows, 44px high, starting at y = 100: middles at 122, 166, 210, 254.
const mids = [122, 166, 210, 254];

test("the gap under the pointer: above the first middle is 0, below the last is the row count", () => {
  assert.equal(slotAt(mids, 90), 0);
  assert.equal(slotAt(mids, 121), 0);
  assert.equal(slotAt(mids, 123), 1);
  assert.equal(slotAt(mids, 200), 2);
  assert.equal(slotAt(mids, 300), 4);
  assert.equal(slotAt([], 50), 0);
});

test("row 2 dropped below row 3 becomes row 3", () => {
  assert.equal(targetIndex(1, slotAt(mids, 230)), 2);
});

test("the first row dropped below the last becomes the last", () => {
  assert.equal(targetIndex(0, slotAt(mids, 400)), 3);
});

test("the last row dropped above the first becomes the first", () => {
  assert.equal(targetIndex(3, slotAt(mids, 0)), 0);
});

test("a row dropped right above or below itself stays where it is", () => {
  assert.equal(targetIndex(1, 1), 1);
  assert.equal(targetIndex(1, 2), 1);
});
