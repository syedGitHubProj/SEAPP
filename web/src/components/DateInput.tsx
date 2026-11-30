"use client";

import { useTranslations } from "next-intl";
import { businessToday, isPastDate } from "@/lib/dates";

const okClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";
/** A field with a problem: red border and background, so it's easy to find and correct. */
export const badInputClass = "min-h-11 w-full rounded-xl border-2 border-red-600 bg-red-50 px-3 text-sm";

export { isPastDate };

/**
 * A date box for dates that can't be in the past (delivery, expected completion). A past date turns
 * the box red with a message straight away; <c>error</c> shows the server's message the same way.
 */
export function FutureDateInput({
  value,
  onChange,
  keep,
  error,
  warning,
  className = okClass,
}: {
  value: string;
  onChange: (value: string) => void;
  /** The date already saved, which may stay even if it has passed. */
  keep?: string | null;
  error?: string | null;
  /** A caution that doesn't stop saving (e.g. later than the date promised to the customer), shown in amber. */
  warning?: string | null;
  className?: string;
}) {
  const te = useTranslations("errors");
  const message = isPastDate(value, keep) ? te("inPast") : error;
  return (
    <>
      <input
        type="date"
        min={businessToday()}
        className={message ? badInputClass : className}
        aria-invalid={message ? true : undefined}
        value={value}
        onChange={(e) => onChange(e.target.value)}
      />
      {message ? (
        <span className="mt-1 block text-xs font-medium text-red-700">{message}</span>
      ) : (
        warning && (
          <span role="status" className="mt-1 block rounded-lg bg-amber-50 px-2 py-1 text-xs font-medium text-amber-900">
            {warning}
          </span>
        )
      )}
    </>
  );
}
