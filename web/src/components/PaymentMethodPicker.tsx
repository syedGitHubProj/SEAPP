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
export function PaymentMethodPicker({ value, onChange }: { value: PaymentMethod; onChange: (m: PaymentMethod) => void }) {
  const t = useTranslations("paymentMethod");
  return (
    <fieldset className="mt-5">
      <legend className="mb-2 text-sm font-semibold">{t("label")}</legend>
      <div className="grid grid-cols-3 gap-2">
        {methods.map((m) => (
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
