import { describe, expect, it } from "vitest";
import { businessToday, periodRange } from "./dates";

describe("business date", () => {
  it("follows Pakistan time, which is five hours ahead of UTC", () => {
    expect(businessToday(new Date("2026-11-28T18:59:00Z"))).toBe("2026-11-28");
    expect(businessToday(new Date("2026-11-28T19:00:00Z"))).toBe("2026-11-29");
  });
});

describe("report periods", () => {
  it("weeks run Monday to Sunday", () => {
    expect(periodRange("week", "2026-11-28")).toEqual({ from: "2026-11-23", to: "2026-11-28" }); // a Saturday
    expect(periodRange("week", "2026-11-29")).toEqual({ from: "2026-11-23", to: "2026-11-29" }); // Sunday ends the week
    expect(periodRange("week", "2026-11-30")).toEqual({ from: "2026-11-30", to: "2026-11-30" }); // Monday starts a new one
  });

  it("months and years start on the first", () => {
    expect(periodRange("month", "2026-11-28")).toEqual({ from: "2026-11-01", to: "2026-11-28" });
    expect(periodRange("year", "2026-11-28")).toEqual({ from: "2026-01-01", to: "2026-11-28" });
  });
});
