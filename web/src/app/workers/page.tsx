"use client";

import { Banknote, ListChecks, Pencil, Plus, RotateCcw } from "lucide-react";
import { useFormatter, useTranslations } from "next-intl";
import { useCallback, useState } from "react";
import { ReasonForm, SaveForm } from "@/components/InlineForm";
import { PaymentMethodPicker } from "@/components/PaymentMethodPicker";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { SidePanel } from "@/components/SidePanel";
import { SwitchActiveButton } from "@/components/SwitchActiveButton";
import { Badge, Button, Card, LoadState, Money, PageHeader, PrototypeNote } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { CommissionDto, ExpenseDto, PaymentMethod, UserDto, WorkerDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { businessToday } from "@/lib/dates";
import { useCan } from "@/lib/session";
import { JobRoles } from "./JobRoles";
import { SignInsWithoutStaff } from "./SignInsWithoutStaff";
import { StaffForm } from "./StaffForm";

type Editing =
  | { mode: "add" }
  | { mode: "link"; user: UserDto }
  | { mode: "edit"; worker: WorkerDto }
  | { mode: "pay"; worker: WorkerDto }
  | { mode: "roles" }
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
  // Admin: sign-ins with no staff record are listed above the staff, to be added or managed.
  const isAdmin = useCan("users.manage");
  const signIns = useApiQuery<UserDto[]>(isAdmin ? "/api/admin/users" : null);
  const closePanel = useCallback(() => setEditing(null), []);
  const reloadAll = () => {
    reload();
    signIns.reload();
  };

  if (!canEdit) return <Card className="p-6 text-center text-sm text-zinc-600">{te("notAllowed")}</Card>;

  return (
    <>
      <PageHeader
        title={t("title")}
        subtitle={t("subtitle")}
        actions={
          editing?.mode !== "roles" && (
            <span className="flex gap-2">
              <Button variant="secondary" onClick={() => setEditing({ mode: "roles" })}>
                <ListChecks className="size-4" /> {t("roles")}
              </Button>
              <Button onClick={() => setEditing({ mode: "add" })}>
                <Plus className="size-4" /> {t("add")}
              </Button>
            </span>
          )
        }
      />

      {editing?.mode === "roles" && <JobRoles onClose={() => setEditing(null)} onChanged={reload} />}

      {editing?.mode === "pay" && (
        <SidePanel label={ts("payFor", { name: editing.worker.name })} onClose={closePanel}>
          <PayStaff
            key={editing.worker.id}
            worker={editing.worker}
            onClose={closePanel}
            onPaid={() => {
              setEditing(null);
              reload();
            }}
            onChanged={reload}
          />
        </SidePanel>
      )}

      {(editing?.mode === "add" || editing?.mode === "edit" || editing?.mode === "link") && (
        <SidePanel label={editing.mode === "edit" ? t("editTitle") : t("addTitle")} onClose={closePanel}>
          <StaffForm
            key={editing.mode === "edit" ? editing.worker.id : editing.mode === "link" ? `link-${editing.user.id}` : "add"}
            worker={editing.mode === "edit" ? editing.worker : null}
            link={editing.mode === "link" ? editing.user : undefined}
            onDone={() => {
              setEditing(null);
              reloadAll();
            }}
            onCancel={closePanel}
          />
        </SidePanel>
      )}

      {isAdmin && editing?.mode !== "roles" && signIns.data && (
        <SignInsWithoutStaff users={signIns.data} onAddToStaff={(user) => setEditing({ mode: "link", user })} onChanged={signIns.reload} />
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
            {
              key: "login",
              label: t("appLogin"),
              render: (w) =>
                w.userName ? (
                  <span className={w.loginActive ? "" : "text-zinc-400 line-through"}>{w.userName}</span>
                ) : (
                  <span className="text-zinc-500">{t("noLoginShort")}</span>
                ),
            },
            {
              key: "commission",
              label: t("commissionShort"),
              align: "end",
              render: (w) =>
                w.commissionPercent === null && w.commissionFixed === null && w.commissionOwed === 0 ? (
                  "—"
                ) : (
                  <span className="inline-flex flex-col items-end">
                    {w.commissionPercent !== null && <span>{w.commissionPercent}%</span>}
                    {w.commissionFixed !== null && (
                      <span>
                        <Money amount={w.commissionFixed} /> {t("perOrder")}
                      </span>
                    )}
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
                  {(w.isActive || w.commissionOwed > 0) && (
                    <Button variant="ghost" className="min-h-9 px-2" onClick={() => setEditing({ mode: "pay", worker: w })} aria-label={ts("payFor", { name: w.name })}>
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
                        reloadAll();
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

/**
 * Pays a staff member in one go: their monthly salary (filled in, less anything already paid for that
 * month) and the commission they are owed (filled in with the full amount), each changeable. Saved as
 * a salary payment and a commission payment, shown below with earlier payments.
 */
function PayStaff({ worker, onPaid, onClose, onChanged }: { worker: WorkerDto; onPaid: () => void; onClose: () => void; onChanged: () => void }) {
  const t = useTranslations("pay");
  const tpm = useTranslations("paymentMethod");
  const format = useFormatter();
  const salaries = useApiQuery<ExpenseDto[]>(`/api/workers/${worker.id}/salaries`);
  const commission = useApiQuery<CommissionDto>(`/api/workers/${worker.id}/commission`);
  const [month, setMonth] = useState(businessToday().slice(0, 7));
  const [salaryText, setSalaryText] = useState<string | null>(null);
  const [commissionText, setCommissionText] = useState<string | null>(null);
  const [method, setMethod] = useState<PaymentMethod>("cash");
  const [note, setNote] = useState("");
  const [reverse, setReverse] = useState<{ id: string; number: string } | null>(null);

  const paidThisMonth = (salaries.data ?? []).filter((e) => !e.isReversed && e.salaryMonth?.startsWith(month)).reduce((s, e) => s + e.amount, 0);
  const salaryDefault = Math.max(0, (worker.monthlySalary ?? 0) - paidThisMonth);
  const owed = commission.data?.owed ?? 0;
  const salary = salaryText === null ? salaryDefault : parseAmount(salaryText || "0");
  const commissionAmount = commissionText === null ? owed : parseAmount(commissionText || "0");
  const total = (salary ?? 0) + (commissionAmount ?? 0);
  const valid = salary !== null && commissionAmount !== null && commissionAmount <= owed && total > 0 && month !== "";
  const outstanding = (commission.data?.orders ?? []).filter((o) => o.outstanding > 0);
  const date = (d: string) => format.dateTime(new Date(`${d}T00:00:00`), { dateStyle: "medium" });
  const monthName = (d: string) => format.dateTime(new Date(`${d.slice(0, 7)}-01T00:00:00`), { month: "long", year: "numeric" });
  const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";

  return (
    <div className="space-y-3">
      {reverse && (
        <ReasonForm
          title={t("reverseTitle", { number: reverse.number })}
          hint={t("reverseHint")}
          confirm={t("reverse")}
          onCancel={() => setReverse(null)}
          onSave={(reason) =>
            api(`/api/workers/commission-payments/${reverse.id}/reverse`, { method: "POST", json: { reason } }).then(() => {
              setReverse(null);
              setCommissionText(null);
              commission.reload();
              onChanged();
            })
          }
        />
      )}
      <SaveForm
        title={t("title", { name: worker.name })}
        canSave={valid}
        saveText={total > 0 ? t("payTotal", { amount: format.number(total) }) : t("pay")}
        onCancel={onClose}
        onSave={() =>
          api(`/api/workers/${worker.id}/pay`, {
            method: "POST",
            json: { month: `${month}-01`, salary: salary ?? 0, commission: commissionAmount ?? 0, method, note },
          }).then(onPaid)
        }
        messages={{ moreThanOwed: t("moreThanOwed") }}
      >
        <h3 className="mb-2 text-sm font-semibold">{t("salary")}</h3>
        <div className="grid gap-3 sm:grid-cols-2">
          <label className="text-sm">
            <span className="mb-1 block font-medium">{t("month")}</span>
            <input type="month" className={inputClass} value={month} onChange={(e) => { setMonth(e.target.value); setSalaryText(null); }} />
          </label>
          <label className="text-sm">
            <span className="mb-1 block font-medium">{t("salaryAmount")}</span>
            <input inputMode="numeric" className={`${inputClass} font-semibold tabular-nums`} value={salaryText ?? String(salaryDefault)} onChange={(e) => setSalaryText(e.target.value)} />
            <span className="mt-1 block text-xs text-zinc-500">
              {worker.monthlySalary === null ? t("noSalarySet") : t("monthlySalary", { amount: format.number(worker.monthlySalary) })}
              {paidThisMonth > 0 && ` ${t("alreadyPaid", { amount: format.number(paidThisMonth) })}`}
            </span>
          </label>
        </div>

        <>
            <h3 className="mb-2 mt-5 text-sm font-semibold">
              {t("commission")}
              {worker.commissionPercent !== null && <span className="font-normal text-zinc-500"> · {t("rate", { percent: worker.commissionPercent })}</span>}
              {worker.commissionFixed !== null && <span className="font-normal text-zinc-500"> · {t("rateFixed", { amount: format.number(worker.commissionFixed) })}</span>}
            </h3>
            {outstanding.length === 0 ? (
              <p className="mb-3 flex justify-between rounded-xl border border-black/10 px-3 py-2 text-sm">
                <span className="text-zinc-600">{worker.commissionPercent === null && worker.commissionFixed === null ? t("noRate") : t("noCommission")}</span>
                <Money amount={0} className="font-semibold" />
              </p>
            ) : (
              <ul className="mb-3 divide-y divide-black/5 rounded-xl border border-black/10 text-sm">
                {outstanding.map((o) => (
                  <li key={o.saleOrderNumber} className="flex flex-wrap justify-between gap-2 px-3 py-2">
                    <span>
                      <span className="font-medium">{o.saleOrderNumber}</span> · {date(o.earnedOn)} · {o.isFixed ? t("fixed") : <>{o.percent}% {t("of")} <Money amount={o.baseAmount} /></>}
                    </span>
                    <Money amount={o.outstanding} className="font-semibold" />
                  </li>
                ))}
                <li className="flex justify-between gap-2 bg-amber-50 px-3 py-2 font-semibold">
                  <span>{t("owed")}</span>
                  <Money amount={owed} />
                </li>
              </ul>
            )}
            <label className="block text-sm">
              <span className="mb-1 block font-medium">{t("commissionAmount")}</span>
              <input
                inputMode="numeric"
                disabled={owed <= 0}
                className={`${inputClass} font-semibold tabular-nums disabled:bg-zinc-100`}
                value={owed <= 0 ? "0" : (commissionText ?? String(owed))}
                onChange={(e) => setCommissionText(e.target.value)}
              />
              {commissionAmount !== null && commissionAmount > owed && <span className="mt-1 block text-xs text-red-700">{t("moreThanOwed")}</span>}
            </label>
        </>

        <PaymentMethodPicker value={method} onChange={setMethod} noCard />
        <label className="mt-3 block text-sm">
          <span className="mb-1 block font-medium">{t("note")}</span>
          <input className={inputClass} value={note} onChange={(e) => setNote(e.target.value)} />
        </label>
        <p className="mt-3 flex justify-between border-t border-black/5 pt-2 text-sm font-semibold">
          <span>{t("total")}</span>
          <Money amount={total} />
        </p>
      </SaveForm>

      <Card className="p-4">
        <h3 className="mb-2 text-sm font-semibold">{t("history")}</h3>
        {(salaries.data ?? []).length === 0 && (commission.data?.payments ?? []).length === 0 ? (
          <p className="text-sm text-zinc-500">{t("nothingPaid")}</p>
        ) : (
          <ul className="divide-y divide-black/5 text-sm">
            {(salaries.data ?? []).map((e) => (
              <li key={e.id} className={`flex flex-wrap justify-between gap-2 py-1.5 ${e.isReversed ? "text-zinc-400 line-through" : ""}`}>
                <span>
                  {t("salaryFor", { month: e.salaryMonth ? monthName(e.salaryMonth) : "" })} · {date(e.date)} · {tpm(e.method)} · {e.number}
                </span>
                <Money amount={e.amount} />
              </li>
            ))}
            {(commission.data?.payments ?? []).map((p) => (
              <li key={p.id} className="flex flex-wrap items-center justify-between gap-2 py-1.5">
                <span className={p.isReversed ? "text-zinc-400 line-through" : ""}>
                  {t("commissionPaid")} · {date(p.date)} · {tpm(p.method)} · {p.number}
                  {p.note && <span className="text-zinc-500"> · {p.note}</span>}
                </span>
                <span className="flex items-center gap-2">
                  {p.isReversed && <Badge tone="gray">{t("reversed")}</Badge>}
                  <Money amount={p.amount} />
                  {!p.isReversed && (
                    <Button variant="ghost" className="min-h-9 px-2" aria-label={t("reverseLabel", { number: p.number })} onClick={() => setReverse({ id: p.id, number: p.number })}>
                      <RotateCcw className="size-4" />
                    </Button>
                  )}
                </span>
              </li>
            ))}
          </ul>
        )}
        <p className="mt-2 text-xs text-zinc-500">{t("salaryReverseHint")}</p>
      </Card>
    </div>
  );
}
