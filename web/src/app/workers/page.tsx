"use client";

import { Banknote, HandCoins, Pencil, Plus, RotateCcw } from "lucide-react";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { ReasonForm, SaveForm } from "@/components/InlineForm";
import { PaymentMethodPicker } from "@/components/PaymentMethodPicker";
import { QuickAddForm } from "@/components/QuickAddForm";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { SwitchActiveButton } from "@/components/SwitchActiveButton";
import { Badge, Button, Card, LoadState, Money, PageHeader, PrototypeNote } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { CommissionDto, ExpenseDto, PaymentMethod, StaffLoginDto, WorkerDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { businessToday } from "@/lib/dates";
import { useCan } from "@/lib/session";

type Editing =
  | { mode: "add" }
  | { mode: "edit"; worker: WorkerDto }
  | { mode: "salary"; worker: WorkerDto }
  | { mode: "commission"; worker: WorkerDto }
  | null;

/**
 * Staff (Manager and Admin): everyone who works at the showroom. Loaders and drivers don't sign in;
 * a salesman's record is linked to their app login and can carry a commission percentage.
 */
export default function WorkersPage() {
  const t = useTranslations("workers");
  const ts = useTranslations("salary");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const format = useFormatter();
  const canEdit = useCan("operations.manage");
  const [showInactive, setShowInactive] = useState(false);
  const [editing, setEditing] = useState<Editing>(null);
  const [problem, setProblem] = useState<unknown>(null);
  const { data, error, loading, reload } = useApiQuery<WorkerDto[]>(canEdit ? `/api/workers${showInactive ? "?includeInactive=true" : ""}` : null);
  const logins = useApiQuery<StaffLoginDto[]>(canEdit ? "/api/workers/logins" : null).data ?? [];

  if (!canEdit) return <Card className="p-6 text-center text-sm text-zinc-600">{te("notAllowed")}</Card>;

  const fields = [
    { name: "name", label: t("name"), required: true, autoComplete: "off" },
    { name: "phone", label: t("phone"), required: true, inputMode: "tel" as const, placeholder: "03xx-xxxxxxx" },
    { name: "role", label: t("role"), required: true, hint: t("roleHint") },
    { name: "address", label: t("address") },
    { name: "monthlySalary", label: t("salary"), inputMode: "numeric" as const },
    { name: "joinedOn", label: t("joined"), type: "date" as const },
    {
      name: "userId",
      label: t("login"),
      hint: t("loginHint"),
      // A login can belong to one staff record: offer the free ones, and this person's own.
      options: [
        { value: "", label: t("noLogin") },
        ...logins
          .filter((l) => l.staffId === null || (editing?.mode === "edit" && l.staffId === editing.worker.id))
          .map((l) => ({ value: l.id, label: `${l.fullName} (${l.userName}) · ${l.role}` })),
      ],
    },
    { name: "commissionPercent", label: t("commission"), inputMode: "numeric" as const, hint: t("commissionHint") },
  ];
  const toInput = (v: Record<string, string>) => ({
    name: v.name,
    phone: v.phone,
    role: v.role,
    address: v.address,
    // A typed salary that isn't an amount goes as -1, so the API reports it next to the field.
    monthlySalary: v.monthlySalary ? parseAmount(v.monthlySalary) ?? -1 : null,
    joinedOn: v.joinedOn || null,
    userId: v.userId || null,
    // A typed percentage that isn't a number goes as -1, so the API reports it next to the field.
    commissionPercent: v.commissionPercent ? (Number.isFinite(Number(v.commissionPercent)) ? Number(v.commissionPercent) : -1) : null,
  });

  return (
    <>
      <PageHeader
        title={t("title")}
        subtitle={t("subtitle")}
        actions={
          editing === null && (
            <Button onClick={() => setEditing({ mode: "add" })}>
              <Plus className="size-4" /> {t("add")}
            </Button>
          )
        }
      />

      {editing?.mode === "salary" && (
        <PaySalary
          key={editing.worker.id}
          worker={editing.worker}
          onCancel={() => setEditing(null)}
          onDone={() => setEditing(null)}
        />
      )}

      {editing?.mode === "commission" && (
        <Commission key={editing.worker.id} worker={editing.worker} onClose={() => setEditing(null)} onChanged={reload} />
      )}

      {(editing?.mode === "add" || editing?.mode === "edit") && (
        <QuickAddForm
          key={editing.mode === "edit" ? `${editing.worker.id}-${logins.length}` : `add-${logins.length}`}
          title={editing.mode === "edit" ? t("editTitle") : t("addTitle")}
          fields={fields}
          initial={
            editing.mode === "edit"
              ? {
                  name: editing.worker.name,
                  phone: editing.worker.phone,
                  role: editing.worker.role,
                  address: editing.worker.address ?? "",
                  monthlySalary: editing.worker.monthlySalary === null ? "" : String(editing.worker.monthlySalary),
                  joinedOn: editing.worker.joinedOn ?? "",
                  userId: editing.worker.userId ?? "",
                  commissionPercent: editing.worker.commissionPercent === null ? "" : String(editing.worker.commissionPercent),
                }
              : {}
          }
          onSave={async (v) => {
            if (editing.mode === "edit") {
              const w = editing.worker;
              await api(`/api/workers/${w.id}`, { method: "PUT", json: { ...toInput(v), isActive: w.isActive, version: w.version } });
            } else {
              await api("/api/workers", { method: "POST", json: toInput(v) });
            }
            setEditing(null);
            reload();
          }}
          onCancel={() => setEditing(null)}
        />
      )}

      <label className="mb-3 flex min-h-10 items-center gap-2 text-sm">
        <input type="checkbox" checked={showInactive} onChange={(e) => setShowInactive(e.target.checked)} className="size-5 accent-brand-700" />
        {t("showInactive")}
      </label>

      {problem !== null && (
        <p role="alert" className="mb-4 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
          {te(errorKey(problem))}
        </p>
      )}

      {data === undefined ? (
        <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />
      ) : (
        <ResponsiveTable
          rows={data}
          rowKey={(w) => w.id}
          empty={t("empty")}
          columns={[
            {
              key: "name",
              label: t("name"),
              primary: true,
              render: (w) => (
                <span className="font-medium">
                  {w.name} {!w.isActive && <Badge>{tc("inactive")}</Badge>}
                </span>
              ),
            },
            { key: "number", label: t("number"), render: (w) => <span className="text-zinc-600">{w.number}</span> },
            { key: "role", label: t("role"), render: (w) => w.role },
            { key: "login", label: t("login"), render: (w) => w.userName ?? <span className="text-zinc-500">{t("noLoginShort")}</span> },
            {
              key: "commission",
              label: t("commissionShort"),
              align: "end",
              render: (w) =>
                w.commissionPercent === null && w.commissionOwed === 0 ? (
                  "—"
                ) : (
                  <span className="inline-flex flex-col items-end">
                    {w.commissionPercent !== null && <span>{w.commissionPercent}%</span>}
                    {w.commissionOwed > 0 && (
                      <span className="text-xs font-semibold text-red-700">
                        {t("owed")} <Money amount={w.commissionOwed} />
                      </span>
                    )}
                  </span>
                ),
            },
            { key: "phone", label: t("phone"), render: (w) => w.phone },
            { key: "salary", label: t("salary"), align: "end", render: (w) => (w.monthlySalary === null ? "—" : <Money amount={w.monthlySalary} />) },
            {
              key: "joined",
              label: t("joined"),
              render: (w) => (w.joinedOn ? format.dateTime(new Date(`${w.joinedOn}T00:00:00`), { dateStyle: "medium" }) : "—"),
            },
            {
              key: "actions",
              label: tc("edit"),
              align: "end",
              render: (w) => (
                <span className="inline-flex flex-wrap justify-end gap-1">
                  {w.isActive && (
                    <Button variant="ghost" className="min-h-9 px-2" onClick={() => setEditing({ mode: "salary", worker: w })} aria-label={ts("payFor", { name: w.name })}>
                      <Banknote className="size-4" />
                    </Button>
                  )}
                  {(w.commissionPercent !== null || w.commissionOwed !== 0) && (
                    <Button variant="ghost" className="min-h-9 px-2" onClick={() => setEditing({ mode: "commission", worker: w })} aria-label={t("commissionFor", { name: w.name })}>
                      <HandCoins className="size-4" />
                    </Button>
                  )}
                  <Button variant="ghost" className="min-h-9 px-2" onClick={() => setEditing({ mode: "edit", worker: w })} aria-label={`${tc("edit")} ${w.name}`}>
                    <Pencil className="size-4" />
                  </Button>
                  <SwitchActiveButton
                    name={w.name}
                    isActive={w.isActive}
                    confirmText={t("switchOffConfirm", { name: w.name })}
                    onSwitch={async (isActive) => {
                      setProblem(null);
                      try {
                        await api(`/api/workers/${w.id}`, { method: "PUT", json: { ...w, isActive } });
                        reload();
                      } catch (e) {
                        setProblem(e);
                      }
                    }}
                  />
                </span>
              ),
            },
          ]}
        />
      )}
      <PrototypeNote>{t("help")}</PrototypeNote>
    </>
  );
}

/** Pays a worker's salary for a month (an expense under Salaries), and shows what was paid before. */
function PaySalary({ worker, onDone, onCancel }: { worker: WorkerDto; onDone: () => void; onCancel: () => void }) {
  const t = useTranslations("salary");
  const format = useFormatter();
  const history = useApiQuery<ExpenseDto[]>(`/api/workers/${worker.id}/salaries`);
  const [month, setMonth] = useState(businessToday().slice(0, 7));
  const [amountText, setAmountText] = useState(worker.monthlySalary === null ? "" : String(worker.monthlySalary));
  const [method, setMethod] = useState<PaymentMethod>("cash");
  const [note, setNote] = useState("");
  const amount = parseAmount(amountText);
  const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";
  return (
    <SaveForm
      title={t("title", { name: worker.name })}
      canSave={month !== "" && amount !== null && amount > 0}
      saveText={t("save")}
      onCancel={onCancel}
      onSave={() => api(`/api/workers/${worker.id}/salary`, { method: "POST", json: { month: `${month}-01`, amount, method, note } }).then(onDone)}
    >
      <div className="grid gap-3 sm:grid-cols-2">
        <label className="text-sm">
          <span className="mb-1 block font-semibold">{t("month")} *</span>
          <input type="month" className={inputClass} value={month} onChange={(e) => setMonth(e.target.value)} />
        </label>
        <label className="text-sm">
          <span className="mb-1 block font-semibold">{t("amount")} *</span>
          <input inputMode="numeric" className={`${inputClass} font-semibold tabular-nums`} value={amountText} onChange={(e) => setAmountText(e.target.value)} />
        </label>
      </div>
      <PaymentMethodPicker value={method} onChange={setMethod} noCard />
      <label className="mt-3 block text-sm">
        <span className="mb-1 block font-semibold">{t("note")}</span>
        <input className={inputClass} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
      <h3 className="mt-4 text-sm font-semibold">{t("history")}</h3>
      {(history.data ?? []).length === 0 ? (
        <p className="text-sm text-zinc-500">{t("none")}</p>
      ) : (
        <ul className="text-sm">
          {history.data!.map((e) => (
            <li key={e.id} className={`flex justify-between gap-2 ${e.isReversed ? "text-zinc-400 line-through" : ""}`}>
              <span>{e.salaryMonth ? format.dateTime(new Date(`${e.salaryMonth}T00:00:00`), { month: "long", year: "numeric" }) : ""}</span>
              <Money amount={e.amount} />
            </li>
          ))}
        </ul>
      )}
    </SaveForm>
  );
}

/** A salesman's commission: what each completed Sale Order earned, payments, and paying what is owed. */
function Commission({ worker, onClose, onChanged }: { worker: WorkerDto; onClose: () => void; onChanged: () => void }) {
  const t = useTranslations("commission");
  const tpm = useTranslations("paymentMethod");
  const format = useFormatter();
  const { data, reload } = useApiQuery<CommissionDto>(`/api/workers/${worker.id}/commission`);
  const [panel, setPanel] = useState<{ kind: "pay" } | { kind: "reverse"; id: string; number: string } | null>(null);
  const [amountText, setAmountText] = useState("");
  const [method, setMethod] = useState<PaymentMethod>("cash");
  const [note, setNote] = useState("");
  const amount = parseAmount(amountText);
  const owed = data?.owed ?? 0;
  const done = () => {
    setPanel(null);
    setAmountText("");
    setNote("");
    reload();
    onChanged();
  };
  const date = (d: string) => format.dateTime(new Date(`${d}T00:00:00`), { dateStyle: "medium" });
  const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";

  return (
    <Card role="region" aria-label={t("title", { name: worker.name })} className="mb-5 p-4">
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <h2 className="font-semibold text-brand-900">{t("title", { name: worker.name })}</h2>
        <span className="flex gap-2">
          {owed > 0 && panel === null && (
            <Button onClick={() => setPanel({ kind: "pay" })}>
              <HandCoins className="size-4" /> {t("pay")}
            </Button>
          )}
          <Button variant="ghost" onClick={onClose}>{t("close")}</Button>
        </span>
      </div>
      <dl className="mb-4 grid grid-cols-3 gap-3 text-sm">
        <div className="rounded-xl bg-brand-50 p-3"><dt className="text-zinc-600">{t("earned")}</dt><dd className="font-semibold"><Money amount={data?.earned ?? 0} /></dd></div>
        <div className="rounded-xl bg-brand-50 p-3"><dt className="text-zinc-600">{t("paid")}</dt><dd className="font-semibold"><Money amount={data?.paid ?? 0} /></dd></div>
        <div className="rounded-xl bg-amber-50 p-3"><dt className="text-zinc-600">{t("owed")}</dt><dd className="font-semibold"><Money amount={owed} /></dd></div>
      </dl>

      {panel?.kind === "pay" && (
        <SaveForm
          title={t("payTitle", { name: worker.name })}
          hint={t("payHint", { amount: format.number(owed) })}
          canSave={amount !== null && amount > 0 && amount <= owed}
          saveText={t("save")}
          onCancel={() => setPanel(null)}
          onSave={() => api(`/api/workers/${worker.id}/commission-payments`, { method: "POST", json: { amount, method, note } }).then(done)}
        >
          <label className="block text-sm">
            <span className="mb-1 block font-semibold">{t("amount")} *</span>
            <input inputMode="numeric" className={`${inputClass} font-semibold tabular-nums`} value={amountText} onChange={(e) => setAmountText(e.target.value)} />
          </label>
          <PaymentMethodPicker value={method} onChange={setMethod} noCard />
          <label className="mt-3 block text-sm">
            <span className="mb-1 block font-semibold">{t("note")}</span>
            <input className={inputClass} value={note} onChange={(e) => setNote(e.target.value)} />
          </label>
        </SaveForm>
      )}
      {panel?.kind === "reverse" && (
        <ReasonForm
          title={t("reverseTitle", { number: panel.number })}
          hint={t("reverseHint")}
          confirm={t("reverse")}
          onCancel={() => setPanel(null)}
          onSave={(reason) => api(`/api/workers/commission-payments/${panel.id}/reverse`, { method: "POST", json: { reason } }).then(done)}
        />
      )}

      <h3 className="mb-1 text-sm font-semibold">{t("orders")}</h3>
      {(data?.orders ?? []).length === 0 ? (
        <p className="mb-3 text-sm text-zinc-500">{t("noOrders")}</p>
      ) : (
        <ul className="mb-3 divide-y divide-black/5 text-sm">
          {data!.orders.map((o) => (
            <li key={o.saleOrderNumber} className="flex flex-wrap justify-between gap-2 py-1.5">
              <span>
                <span className="font-medium">{o.saleOrderNumber}</span> · {date(o.earnedOn)} · {o.percent}% {t("of")} <Money amount={o.baseAmount} />
              </span>
              <Money amount={o.amount} className="font-semibold" />
            </li>
          ))}
        </ul>
      )}
      <h3 className="mb-1 text-sm font-semibold">{t("payments")}</h3>
      {(data?.payments ?? []).length === 0 ? (
        <p className="text-sm text-zinc-500">{t("noPayments")}</p>
      ) : (
        <ul className="divide-y divide-black/5 text-sm">
          {data!.payments.map((p) => (
            <li key={p.id} className="flex flex-wrap items-center justify-between gap-2 py-1.5">
              <span className={p.isReversed ? "text-zinc-400 line-through" : ""}>
                <span className="font-medium">{p.number}</span> · {date(p.date)} · {tpm(p.method)} · {p.paidBy}
                {p.note && <span className="text-zinc-500"> · {p.note}</span>}
              </span>
              <span className="flex items-center gap-2">
                {p.isReversed && <Badge tone="gray">{t("reversed")}</Badge>}
                <Money amount={p.amount} className="font-semibold" />
                {!p.isReversed && (
                  <Button variant="ghost" className="min-h-9 px-2" aria-label={t("reverseLabel", { number: p.number })} onClick={() => setPanel({ kind: "reverse", id: p.id, number: p.number })}>
                    <RotateCcw className="size-4" />
                  </Button>
                )}
              </span>
            </li>
          ))}
        </ul>
      )}
    </Card>
  );
}
