/**
 * Today's date (yyyy-mm-dd) on the business's calendar: Asia/Karachi, UTC+5 with no daylight saving,
 * the same as the API. The computer's own date can already be a different day.
 */
export function businessToday(now: Date = new Date()): string {
  return new Date(now.getTime() + 5 * 60 * 60 * 1000).toISOString().slice(0, 10);
}

export type PeriodKind = "week" | "month" | "year";

/**
 * A report period that ends today: this week (from Monday; weeks run Monday to Sunday), this
 * month or this year, on the business's calendar.
 */
export function periodRange(kind: PeriodKind, today: string = businessToday()): { from: string; to: string } {
  if (kind === "year") return { from: `${today.slice(0, 4)}-01-01`, to: today };
  if (kind === "month") return { from: `${today.slice(0, 8)}01`, to: today };
  const d = new Date(`${today}T00:00:00Z`);
  const sinceMonday = (d.getUTCDay() + 6) % 7;
  return { from: new Date(d.getTime() - sinceMonday * 86_400_000).toISOString().slice(0, 10), to: today };
}

/** True when a date (YYYY-MM-DD) is before today in Pakistan time. `keep` (a date already saved) is allowed even if it has passed. */
export function isPastDate(value: string, keep?: string | null, today: string = businessToday()): boolean {
  return value !== "" && value !== keep && value < today;
}

/** True when a factory date (YYYY-MM-DD) is after the delivery date promised to the customer. */
export function isAfterPromised(factoryDate: string, promised: string | null | undefined): boolean {
  return factoryDate !== "" && !!promised && factoryDate > promised;
}
