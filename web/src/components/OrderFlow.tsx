"use client";

import { Trash2 } from "lucide-react";
import { useTranslations } from "next-intl";
import { DesignImage } from "@/components/DesignArt";
import { Card, LinkButton, Money } from "@/components/ui";
import {
  draftItemListTotal,
  draftItemOptions,
  draftItemTotal,
  draftLineLabel,
  draftTotal,
  removeDraftItem,
  useDraft,
  type DraftItem,
} from "@/lib/prototype-store";

const steps = ["selectDesigns", "customise", "customerPayment", "confirm"] as const;

/** Step indicator for the new-order wizard (1-based current step). */
export function OrderSteps({ current }: { current: 1 | 2 | 3 | 4 }) {
  const t = useTranslations("orderSteps");
  return (
    <ol className="mb-5 flex items-center gap-1" aria-label={t("label")}>
      {steps.map((s, i) => {
        const n = i + 1;
        const done = n < current;
        const active = n === current;
        return (
          <li key={s} className="flex flex-1 items-center gap-1" aria-current={active ? "step" : undefined}>
            <span className="flex flex-col items-center gap-1 text-center">
              <span
                className={`flex size-7 items-center justify-center rounded-full text-xs font-semibold ${
                  active ? "bg-brand-700 text-white" : done ? "bg-brand-200 text-brand-900" : "bg-zinc-200 text-zinc-600"
                }`}
              >
                {n}
              </span>
              <span className={`hidden text-xs sm:block ${active ? "font-semibold text-brand-800" : "text-zinc-500"}`}>{t(s)}</span>
            </span>
            {n < steps.length && <span className="h-px flex-1 bg-zinc-300" />}
          </li>
        );
      })}
    </ol>
  );
}

export function DraftItemRow({ item, editable = true }: { item: DraftItem; editable?: boolean }) {
  const t = useTranslations("newOrder");
  const extras = draftItemOptions(item);
  const total = draftItemTotal(item);
  const listTotal = draftItemListTotal(item);
  return (
    <div className="flex items-start gap-3 py-3">
      <DesignImage photoUrl={item.photoUrl} category={item.art} alt={item.designName} className="size-14 shrink-0 rounded-xl" />
      <div className="min-w-0 flex-1">
        <div className="truncate font-medium">{item.designName}</div>
        {(item.designCode || extras) && <div className="truncate text-xs text-zinc-500">{[item.designCode, extras].filter(Boolean).join(" · ")}</div>}
        {item.designId !== null && (
          <ul className="mt-1 space-y-0.5 text-xs text-zinc-700">
            {item.lines.map((l, i) => (
              <li key={i} className="flex justify-between gap-2">
                <span className="min-w-0 truncate">{draftLineLabel(l)}</span>
                <Money amount={l.agreedUnitPrice * l.quantity} />
              </li>
            ))}
          </ul>
        )}
        {item.designId === null && item.lines[0].quantity > 1 && <div className="text-xs text-zinc-500">×{item.lines[0].quantity}</div>}
        <div className="flex items-baseline gap-2">
          <Money amount={total} className="text-sm font-semibold" />
          {listTotal !== null && total < listTotal && (
            <s className="text-xs text-zinc-400">
              <Money amount={listTotal} />
            </s>
          )}
        </div>
      </div>
      {editable && (
        <div className="flex shrink-0">
          <button
            type="button"
            onClick={() => removeDraftItem(item.id)}
            aria-label={t("removeItem", { name: item.designName })}
            className="flex size-10 items-center justify-center rounded-lg text-red-600 hover:bg-red-50"
          >
            <Trash2 className="size-4" />
          </button>
        </div>
      )}
    </div>
  );
}

/** Running order summary shown beside the catalogue on wide screens. */
export function OrderSummaryPanel() {
  const t = useTranslations("newOrder");
  const draft = useDraft();
  if (draft.items.length === 0) return null;
  return (
    <Card className="p-4">
      <h2 className="font-semibold text-brand-900">{t("summaryTitle")}</h2>
      <p className="text-xs text-zinc-500">{t("selectedItems", { count: draft.items.length })}</p>
      <div className="divide-y divide-black/5">
        {draft.items.map((i) => (
          <DraftItemRow key={i.id} item={i} />
        ))}
      </div>
      <div className="mt-2 flex justify-between border-t border-black/5 pt-3 font-semibold">
        <span>{t("total")}</span>
        <Money amount={draftTotal(draft)} />
      </div>
      <LinkButton href="/orders/new" className="mt-4 w-full">
        {t("nextCustomer")}
      </LinkButton>
    </Card>
  );
}
