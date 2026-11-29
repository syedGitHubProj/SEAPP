"use client";

import { Plus, RotateCcw } from "lucide-react";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { ReasonForm, SaveForm } from "@/components/InlineForm";
import { PaymentMethodPicker } from "@/components/PaymentMethodPicker";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { Badge, Button, Card, LoadState, Money, PageHeader, PrototypeNote } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { ExpenseCategoryDto, ExpenseDto, PaymentMethod, WorkerDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { businessToday } from "@/lib/dates";
import { useCan } from "@/lib/session";

const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";


/** Expenses, entered by Manager or Admin and counted straight away. Mistakes are reversed. */
export default function ExpensesPage() {
  const t = useTranslations("expenses");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const tpm = useTranslations("paymentMethod");
  const format = useFormatter();
  const allowed = useCan("operations.manage");
  // This month so far, on the business's calendar (Pakistan time), like the books.
  const today = businessToday();
  const [from, setFrom] = useState(`${today.slice(0, 8)}01`);
  const [to, setTo] = useState(today);
  const [panel, setPanel] = useState<{ kind: "add" } | { kind: "reverse"; expense: ExpenseDto } | null>(null);
  const { data, error, loading, reload } = useApiQuery<ExpenseDto[]>(allowed ? `/api/finance/expenses?from=${from}&to=${to}` : null);

  if (!allowed) return <Card className="p-6 text-center text-sm text-zinc-600">{te("notAllowed")}</Card>;

  const total = (data ?? []).filter((e) => !e.isReversed).reduce((s, e) => s + e.amount, 0);
  const done = () => {
    setPanel(null);
    reload();
  };

  return (
    <>
      <PageHeader
        title={t("title")}
        subtitle={t("subtitle")}
        actions={
          <Button onClick={() => setPanel({ kind: "add" })}>
            <Plus className="size-4" /> {t("add")}
          </Button>
        }
      />

      {panel?.kind === "add" && <AddExpense onCancel={() => setPanel(null)} onDone={done} />}
      {panel?.kind === "reverse" && (
        <ReasonForm
          title={t("reverseTitle", { number: panel.expense.number })}
          hint={t("reverseHint")}
          confirm={t("reverse")}
          onCancel={() => setPanel(null)}
          onSave={(reason) => api(`/api/finance/expenses/${panel.expense.id}/reverse`, { method: "POST", json: { reason } }).then(done)}
        />
      )}

      <div className="mb-4 flex flex-wrap items-end gap-3">
        <label className="text-sm">
          <span className="mb-1 block font-medium">{t("from")}</span>
          <input type="date" className={inputClass} value={from} onChange={(e) => e.target.value && setFrom(e.target.value)} />
        </label>
        <label className="text-sm">
          <span className="mb-1 block font-medium">{t("to")}</span>
          <input type="date" className={inputClass} value={to} onChange={(e) => e.target.value && setTo(e.target.value)} />
        </label>
        <Card className="ms-auto px-4 py-2 text-sm">
          <span className="text-zinc-600">{t("total")}: </span>
          <Money amount={total} className="text-lg font-semibold text-red-700" />
        </Card>
      </div>

      {data === undefined ? (
        <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />
      ) : (
        <ResponsiveTable
          rows={data}
          rowKey={(e) => e.id}
          empty={t("empty")}
          columns={[
            { key: "date", label: t("date"), render: (e) => format.dateTime(new Date(`${e.date}T00:00:00`), { dateStyle: "medium" }) },
            {
              key: "description",
              label: t("description"),
              primary: true,
              render: (e) => (
                <span className={e.isReversed ? "text-zinc-400 line-through" : "font-medium"}>
                  {e.description} {e.isReversed && <Badge tone="gray">{t("reversed")}</Badge>}
                </span>
              ),
            },
            { key: "category", label: t("category"), render: (e) => [e.category, e.workerName, e.saleOrderNumber].filter(Boolean).join(" · ") },
            { key: "number", label: t("number"), render: (e) => <span className="text-zinc-600">{e.number}</span> },
            { key: "method", label: t("method"), render: (e) => tpm(e.method) },
            { key: "by", label: t("enteredBy"), render: (e) => e.enteredBy },
            { key: "amount", label: t("amount"), align: "end", render: (e) => <Money amount={e.amount} /> },
            {
              key: "actions",
              label: "",
              align: "end",
              render: (e) =>
                !e.isReversed && (
                  <Button variant="ghost" className="min-h-9 px-2" aria-label={t("reverseLabel", { number: e.number })} onClick={() => setPanel({ kind: "reverse", expense: e })}>
                    <RotateCcw className="size-4" />
                  </Button>
                ),
            },
          ]}
        />
      )}
      <PrototypeNote>{t("help")}</PrototypeNote>
    </>
  );
}

function AddExpense({ onDone, onCancel }: { onDone: () => void; onCancel: () => void }) {
  const t = useTranslations("expenses");
  const categories = useApiQuery<ExpenseCategoryDto[]>("/api/finance/expense-categories").data ?? [];
  const [categoryId, setCategoryId] = useState("");
  const [description, setDescription] = useState("");
  const [amountText, setAmountText] = useState("");
  const [method, setMethod] = useState<PaymentMethod>("cash");
  const [saleOrderNumber, setSaleOrderNumber] = useState("");
  const [workerId, setWorkerId] = useState("");
  const staff = useApiQuery<WorkerDto[]>("/api/workers").data ?? [];
  const amount = parseAmount(amountText);
  return (
    <SaveForm
      title={t("addTitle")}
      canSave={categoryId !== "" && description.trim() !== "" && amount !== null && amount > 0}
      saveText={t("save")}
      onCancel={onCancel}
      onSave={() => api("/api/finance/expenses", { method: "POST", json: { categoryId, description, amount, method, saleOrderNumber, workerId: workerId || null } }).then(onDone)}
    >
      <label className="mb-3 block text-sm">
        <span className="mb-1 block font-semibold">{t("category")} *</span>
        <select className={inputClass} value={categoryId} onChange={(e) => setCategoryId(e.target.value)}>
          <option value="">{t("chooseCategory")}</option>
          {categories.map((c) => (
            <option key={c.id} value={c.id}>{c.name}</option>
          ))}
        </select>
      </label>
      <label className="mb-3 block text-sm">
        <span className="mb-1 block font-semibold">{t("description")} *</span>
        <input className={inputClass} value={description} onChange={(e) => setDescription(e.target.value)} />
      </label>
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{t("amount")} *</span>
        <input inputMode="numeric" className={`${inputClass} font-semibold tabular-nums`} value={amountText} onChange={(e) => setAmountText(e.target.value)} />
      </label>
      <PaymentMethodPicker value={method} onChange={setMethod} noCard label={t("method")} />
      <label className="mt-4 block text-sm">
        <span className="mb-1 block font-semibold">{t("forStaff")}</span>
        <select className={inputClass} value={workerId} onChange={(e) => setWorkerId(e.target.value)}>
          <option value="">{t("noStaff")}</option>
          {staff.map((w) => (
            <option key={w.id} value={w.id}>{w.name} · {w.role}</option>
          ))}
        </select>
        <span className="mt-1 block text-xs text-zinc-500">{t("forStaffHint")}</span>
      </label>
      <label className="mt-4 block text-sm">
        <span className="mb-1 block font-semibold">{t("forOrder")}</span>
        <input className={inputClass} placeholder="SO-000145" value={saleOrderNumber} onChange={(e) => setSaleOrderNumber(e.target.value)} />
        <span className="mt-1 block text-xs text-zinc-500">{t("forOrderHint")}</span>
      </label>
    </SaveForm>
  );
}
