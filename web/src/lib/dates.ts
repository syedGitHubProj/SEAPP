/**
 * Today's date (yyyy-mm-dd) on the business's calendar: Asia/Karachi, UTC+5 with no daylight saving,
 * the same as the API. The computer's own date can already be a different day.
 */
export function businessToday(now: Date = new Date()): string {
  return new Date(now.getTime() + 5 * 60 * 60 * 1000).toISOString().slice(0, 10);
}
