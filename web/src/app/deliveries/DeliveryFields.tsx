"use client";

import { useTranslations } from "next-intl";
import { FutureDateInput } from "@/components/DateInput";
import { useApiQuery } from "@/lib/api";
import type { WorkerDto } from "@/lib/api-types";

export interface DeliveryValues {
  scheduledFor: string;
  address: string;
  note: string;
  workerIds: string[];
}

const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";

/** Date, address, team and note: used when scheduling a delivery and when changing it. */
/** <c>keep</c> is the date already saved, which may stay even if it has passed. */
export function DeliveryFields({ values, onChange, keep }: { values: DeliveryValues; onChange: (v: DeliveryValues) => void; keep?: string }) {
  const t = useTranslations("deliveryForm");
  const workers = useApiQuery<WorkerDto[]>("/api/workers").data;
  const toggle = (id: string, on: boolean) =>
    onChange({ ...values, workerIds: on ? [...values.workerIds, id] : values.workerIds.filter((w) => w !== id) });

  return (
    <div className="space-y-4">
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{t("date")} *</span>
        <FutureDateInput value={values.scheduledFor} keep={keep} onChange={(scheduledFor) => onChange({ ...values, scheduledFor })} />
      </label>
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{t("address")} *</span>
        <input className={inputClass} value={values.address} onChange={(e) => onChange({ ...values, address: e.target.value })} />
      </label>
      <fieldset>
        <legend className="mb-1 text-sm font-semibold">{t("team")}</legend>
        <p className="mb-2 text-xs text-zinc-500">{t("teamHint")}</p>
        {workers?.length === 0 && <p className="text-sm text-zinc-600">{t("noWorkers")}</p>}
        <ul className="grid gap-2 sm:grid-cols-2">
          {(workers ?? []).map((w) => (
            <li key={w.id}>
              <label className="flex min-h-11 items-center gap-3 rounded-xl border border-black/10 px-3 text-sm">
                <input type="checkbox" checked={values.workerIds.includes(w.id)} onChange={(e) => toggle(w.id, e.target.checked)} className="size-5 accent-brand-700" />
                <span className="min-w-0">
                  <span className="block font-medium">{w.name}</span>
                  <span className="block text-xs text-zinc-500">{w.role}</span>
                </span>
              </label>
            </li>
          ))}
        </ul>
      </fieldset>
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{t("note")}</span>
        <input className={inputClass} value={values.note} onChange={(e) => onChange({ ...values, note: e.target.value })} />
      </label>
    </div>
  );
}
