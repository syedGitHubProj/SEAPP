import { describe, expect, it } from "vitest";
import { businessToday } from "./dates";

describe("business date", () => {
  it("follows Pakistan time, which is five hours ahead of UTC", () => {
    expect(businessToday(new Date("2026-11-28T18:59:00Z"))).toBe("2026-11-28");
    expect(businessToday(new Date("2026-11-28T19:00:00Z"))).toBe("2026-11-29");
  });
});
