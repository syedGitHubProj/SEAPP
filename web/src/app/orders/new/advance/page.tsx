"use client";

import { useRouter } from "next/navigation";
import { useTranslations } from "next-intl";
import { useState } from "react";
import { OrderSteps } from "@/components/OrderFlow";
import { PaymentMethodPicker } from "@/components/PaymentMethodPicker";
import { Button, Card, LinkButton, Money, PageHeader } from "@/components/ui";
import { api, ApiError, errorKey } from "@/lib/api";
import type { CustomerDto, PaymentMethod, SaleOrderDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { balanceDue } from "@/lib/orders";
import { clearDraft, draftToOrderLines, draftTotal, updateDraft, useDraft } from "@/lib/prototype-store";

export default function ReceiveAdvancePage() {
  const t = useTranslations("advance");
  const te = useTranslations("errors");
  const router = useRouter();
  const draft = useDraft();
  const total = draftTotal(draft);
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<unknown>(null);

  const [amountText, setAmountText] = useState("");
  const [method, setMethod] = useState<PaymentMethod>("cash");
  const [notes, setNotes] = useState("");

  // No advance is required; a blank amount saves the order without one.
  const amount = amountText.trim() === "" ? 0 : parseAmount(amountText);
  const valid = amount !== null && amount >= 0 && amount <= total;

  if (draft.items.length === 0) {
    return (
      <Card className="p-6 text-center">
        <p className="mb-4 text-sm text-zinc-600">{t("noOrder")}</p>
        <LinkButton href="/catalog">{t("startOrder")}</LinkButton>
      </Card>
    );
  }

  const record = async () => {
    setSaving(true);
    setSaveError(null);
    try {
      // A customer typed in during the order is saved to the customer list first. The draft then
      // points at them, so trying again after a problem doesn't add them twice.
      let customerId = draft.customerId;
      if (draft.newCustomer) {
        const created = await api<CustomerDto>("/api/customers", { method: "POST", json: draft.newCustomer });
        customerId = created.id;
        updateDraft({ customerId: created.id, customerName: created.name, newCustomer: null });
      }
      // The API looks every item up in the catalogue again and keeps a snapshot on each line.
      const order = await api<SaleOrderDto>("/api/sale-orders", {
        method: "POST",
        json: {
          customerId,
          deliveryDate: draft.deliveryDate,
          lines: draftToOrderLines(draft),
          advance: amount ? { method, amount, note: notes } : null,
        },
      });
      clearDraft();
      // Next.js keeps this page alive; start clean next time.
      setSaving(false);
      setAmountText("");
      setNotes("");
      router.push(`/orders/new/done?number=${order.number}`);
    } catch (e) {
      setSaveError(e);
      setSaving(false);
    }
  };

  const fieldProblem = saveError instanceof ApiError && saveError.status === 400 ? Object.keys(saveError.fields) : [];

  return (
    <>
      <OrderSteps current={3} />
      <PageHeader title={t("title")} subtitle={t("subtitle")} />
      <Card className="mx-auto max-w-lg p-4">
        <div className="flex justify-between text-sm">
          <span className="text-zinc-600">{t("orderTotal")}</span>
          <Money amount={total} className="font-semibold" />
        </div>

        <label className="mt-5 block text-sm">
          <span className="mb-1 block font-semibold">{t("advanceAmount")}</span>
          <input
            inputMode="numeric"
            value={amountText}
            onChange={(e) => setAmountText(e.target.value)}
            placeholder="80,000"
            className="min-h-12 w-full rounded-xl border border-black/10 px-3 text-lg font-semibold tabular-nums"
          />
          <span className="mt-1 block text-xs text-zinc-500">{t("advanceHint")}</span>
        </label>
        {amount !== null && amount > total && <p className="mt-1 text-xs text-red-700">{t("tooMuch")}</p>}
        {amount === null && <p className="mt-1 text-xs text-red-700">{te("invalidAmount")}</p>}

        {amount !== null && amount > 0 && (
          <>
            <PaymentMethodPicker value={method} onChange={setMethod} />
            <label className="mt-5 block text-sm">
              <span className="mb-1 block font-semibold">{t("notes")}</span>
              <textarea value={notes} onChange={(e) => setNotes(e.target.value)} rows={2} className="w-full rounded-xl border border-black/10 p-3" />
            </label>
          </>
        )}

        <dl className="mt-5 space-y-1 border-t border-black/5 pt-3 text-sm">
          <div className="flex justify-between"><dt className="text-zinc-600">{t("advanceReceived")}</dt><dd><Money amount={amount ?? 0} /></dd></div>
          <div className="flex justify-between font-semibold"><dt>{t("balance")}</dt><dd><Money amount={balanceDue(total, amount ?? 0)} /></dd></div>
        </dl>

        {saveError !== null && (
          <div role="alert" className="mt-4 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
            <p>{te(errorKey(saveError))}</p>
            {fieldProblem.some((f) => f.startsWith("lines")) && <p className="mt-1">{t("itemsChanged")}</p>}
            {fieldProblem.includes("deliveryDate") && <p className="mt-1">{t("dateInPast")}</p>}
          </div>
        )}
        <Button className="mt-5 w-full" disabled={!valid || saving} onClick={() => void record()}>
          {saving ? t("saving") : amount ? t("saveWithAdvance") : t("saveWithoutAdvance")}
        </Button>
      </Card>
    </>
  );
}
