"use client";

import { Banknote, Pencil, Plus } from "lucide-react";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { SaveForm } from "@/components/InlineForm";
import { PaymentMethodPicker } from "@/components/PaymentMethodPicker";
import { QuickAddForm } from "@/components/QuickAddForm";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { SwitchActiveButton } from "@/components/SwitchActiveButton";
import { Badge, Button, Card, LoadState, Money, PageHeader, PrototypeNote } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { ExpenseDto, PaymentMethod, WorkerDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { businessToday } from "@/lib/dates";
import { useCan } from "@/lib/session";

type Editing = { mode: "add" } | { mode: "edit"; worker: WorkerDto } | { mode: "salary"; worker: WorkerDto } | null;

/** Manager and Admin keep the workers who go on deliveries. Workers don't sign in. */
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

  if (!canEdit) return <Card className="p-6 text-center text-sm text-zinc-600">{te("notAllowed")}</Card>;

  const fields = [
    { name: "name", label: t("name"), required: true, autoComplete: "off" },
    { name: "phone", label: t("phone"), required: true, inputMode: "tel" as const, placeholder: "03xx-xxxxxxx" },
    { name: "role", label: t("role"), required: true, hint: t("roleHint") },
    { name: "address", label: t("address") },
    { name: "monthlySalary", label: t("salary"), inputMode: "numeric" as const },
    { name: "joinedOn", label: t("joined"), type: "date" as const },
  ];
  const toInput = (v: Record<string, string>) => ({
    name: v.name,
    phone: v.phone,
    role: v.role,
    address: v.address,
    // A typed salary that isn't an amount goes as -1, so the API reports it next to the field.
    monthlySalary: v.monthlySalary ? parseAmount(v.monthlySalary) ?? -1 : null,
    joinedOn: v.joinedOn || null,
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

      {editing !== null && editing.mode !== "salary" && (
        <QuickAddForm
          key={editing.mode === "edit" ? editing.worker.id : "add"}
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
