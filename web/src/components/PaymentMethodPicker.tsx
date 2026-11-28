"use client";

import { Banknote, Building2, CreditCard } from "lucide-react";
import { useTranslations } from "next-intl";
import type { PaymentMethod } from "@/lib/api-types";

const methods: { id: PaymentMethod; icon: typeof Banknote }[] = [
  { id: "cash", icon: Banknote },
  { id: "bank", icon: Building2 },
  { id: "card", icon: CreditCard },
];

/** Cash, bank transfer or card: three big buttons, one pressed. */
export function PaymentMethodPicker({
  value,
  onChange,
  noCard = false,
  label,
}: {
  value: PaymentMethod;
  onChange: (m: PaymentMethod) => void;
  /** Money we pay out goes by cash or bank only. */
  noCard?: boolean;
  label?: string;
}) {
  const t = useTranslations("paymentMethod");
  return (
    <fieldset className="mt-5">
      <legend className="mb-2 text-sm font-semibold">{label ?? t("label")}</legend>
      <div className={`grid gap-2 ${noCard ? "grid-cols-2" : "grid-cols-3"}`}>
        {methods.filter((m) => !noCard || m.id !== "card").map((m) => (
          <button
            key={m.id}
            type="button"
            aria-pressed={value === m.id}
            onClick={() => onChange(m.id)}
            className={`flex min-h-16 flex-col items-center justify-center gap-1.5 rounded-xl border text-sm font-medium ${
              value === m.id ? "border-brand-700 bg-brand-50 text-brand-800 ring-1 ring-brand-700" : "border-black/10"
            }`}
          >
            <m.icon className="size-5" />
            {t(m.id)}
          </button>
        ))}
      </div>
    </fieldset>
  );
}
