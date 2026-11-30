"use client";

import { ArrowLeft, Ban, Banknote, Check, Hammer, PackageCheck, Pencil, Printer, RotateCcw, X } from "lucide-react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { FutureDateInput, isPastDate } from "@/components/DateInput";
import { ReasonForm, SaveForm } from "@/components/InlineForm";
import { PaymentMethodPicker } from "@/components/PaymentMethodPicker";
import { PoStatusBadge } from "@/components/StatusBadge";
import { Badge, Button, Card, LinkButton, LoadState, Money, PageHeader } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { FactoryDto, FactoryPaymentDto, PaymentMethod, PurchaseOrderDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { isAfterPromised } from "@/lib/dates";
import { useCan } from "@/lib/session";

type Panel = "approve" | "reject" | "edit" | "cancel" | null;

const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";

export function PurchaseOrderDetail() {
  const t = useTranslations("poDetail");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const number = useSearchParams().get("number") ?? "";
  const { data: po, error, loading, reload } = useApiQuery<PurchaseOrderDto>(number ? `/api/purchase-orders/${encodeURIComponent(number)}` : null);

  if (!po) {
    if (!number || (error && errorKey(error) === "notFound")) {
      return (
        <Card className="p-6 text-center">
          <p className="mb-4 text-sm text-zinc-600">{t("notFound", { number })}</p>
          <LinkButton href="/factory-orders">{t("back")}</LinkButton>
        </Card>
      );
    }
    return <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />;
  }
  return <Detail key={po.version} po={po} reload={reload} />;
}

function Detail({ po, reload }: { po: PurchaseOrderDto; reload: () => void }) {
  const t = useTranslations("poDetail");
  const format = useFormatter();
  // Only Manager and Admin approve and see costs. A Salesman sees only factory orders they placed.
  const manages = useCan("operations.manage");
  const [panel, setPanel] = useState<Panel>(null);
  const date = (d: string) => format.dateTime(new Date(`${d}T00:00:00`), { dateStyle: "medium" });
  const done = () => {
    setPanel(null);
    reload();
  };
  const post = (path: string, json: unknown) => api(`/api/purchase-orders/${po.number}${path}`, { method: "POST", json }).then(done);

  const waiting = po.status === "pendingApproval";
  const closed = po.status === "received" || po.status === "cancelled";
  const canChange = manages ? !closed : waiting || po.status === "rejected";
  // Once goods have arrived the factory order can't be cancelled.
  const canCancel = canChange && po.status !== "partlyReceived";

  return (
    <>
      <Link href="/factory-orders" className="mb-3 inline-flex min-h-10 items-center gap-1 text-sm font-medium text-brand-700">
        <ArrowLeft className="size-4 rtl:rotate-180" /> {t("back")}
      </Link>
      <PageHeader
        title={t("title", { number: po.number })}
        subtitle={t("subtitle", { factory: po.factoryName, saleOrder: po.saleOrderNumber, customer: po.customerName, by: po.createdBy })}
        actions={
          <span className="flex flex-wrap gap-2">
            {/* Opens the factory order on screen first; print or download from there. */}
            <LinkButton href={`/print/factory-order?number=${po.number}`} variant="ghost">
              <Printer className="size-4" /> {t("print")}
            </LinkButton>
            {manages && waiting && (
              <>
                <Button onClick={() => setPanel("approve")}>
                  <Check className="size-4" /> {t("approve")}
                </Button>
                <Button variant="secondary" onClick={() => setPanel("reject")}>
                  <X className="size-4" /> {t("reject")}
                </Button>
              </>
            )}
            {manages && po.status === "ordered" && (
              <Button onClick={() => void post("/production", { version: po.version })}>
                <Hammer className="size-4" /> {t("startProduction")}
              </Button>
            )}
            {manages && ["ordered", "inProduction", "partlyReceived"].includes(po.status) && (
              <LinkButton href={`/receiving/new?po=${po.number}`}>
                <PackageCheck className="size-4" /> {t("receive")}
              </LinkButton>
            )}
            {canChange && (
              <Button variant="secondary" onClick={() => setPanel("edit")}>
                <Pencil className="size-4" /> {t("edit")}
              </Button>
            )}
            {canCancel && (
              <Button variant="ghost" className="text-red-700" onClick={() => setPanel("cancel")}>
                <Ban className="size-4" /> {t("cancel")}
              </Button>
            )}
          </span>
        }
      />

      {po.status === "rejected" && (
        <div role="status" className="mb-4 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
          <p className="font-semibold">{t("rejected", { reason: po.rejectReason ?? "" })}</p>
          {!manages && <p>{t("rejectedHint")}</p>}
        </div>
      )}
      {po.status === "cancelled" && (
        <p role="status" className="mb-4 rounded-xl bg-zinc-100 px-3 py-2 text-sm text-zinc-700">{t("cancelled", { reason: po.cancelReason ?? "" })}</p>
      )}
      {waiting && <p role="status" className="mb-4 rounded-xl bg-amber-50 px-3 py-2 text-sm text-amber-900">{t("waiting")}</p>}

      {panel === "approve" && <ApproveForm po={po} onCancel={() => setPanel(null)} onSave={(lines) => post("/approve", { version: po.version, lines })} />}
      {panel === "reject" && (
        <ReasonForm title={t("rejectTitle")} hint="" confirm={t("reject")} onCancel={() => setPanel(null)} onSave={(reason) => post("/reject", { reason, version: po.version })} />
      )}
      {panel === "cancel" && (
        <ReasonForm title={t("cancelTitle")} hint={t("cancelHint")} confirm={t("cancel")} onCancel={() => setPanel(null)} onSave={(reason) => post("/cancel", { reason, version: po.version })} />
      )}
      {panel === "edit" && (
        <EditForm
          po={po}
          resend={po.status === "rejected"}
          onCancel={() => setPanel(null)}
          onSave={(json) => api(`/api/purchase-orders/${po.number}`, { method: "PUT", json }).then(done)}
        />
      )}

      <div className="mb-5 grid grid-cols-2 gap-3 lg:grid-cols-4">
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{t("status")}</div>
          <div className="mt-1 flex flex-wrap gap-1">
            <PoStatusBadge status={po.status} />
            {po.isLate && <PoStatusBadge status="late" />}
          </div>
        </Card>
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{t("expected")}</div>
          <div className="font-semibold">{date(po.expectedDate)}</div>
        </Card>
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{t("ordered")}</div>
          <div className="font-semibold">{date(po.orderDate)}</div>
        </Card>
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{po.totalCost !== null ? t("totalCost") : t("sellingTotal")}</div>
          <Money amount={po.totalCost ?? po.sellingTotal} className="font-semibold" />
        </Card>
      </div>

      <section aria-label={t("items")}>
        <h2 className="mb-3 font-semibold text-brand-900">{t("items")}</h2>
        <Card className="divide-y divide-black/5">
          {po.lines.map((l) => (
            <div key={l.id} className="flex flex-wrap items-baseline justify-between gap-x-4 gap-y-1 p-4 text-sm">
              <div className="min-w-0">
                <div className="flex flex-wrap items-center gap-2 font-medium">
                  {l.itemName} <span className="text-zinc-500">× {l.quantity}</span>
                  {l.receiptNumber && <PoStatusBadge status="received" />}
                </div>
                <div className="text-xs text-zinc-500">{[l.designCode, l.designName, l.materialName, l.colorName].filter(Boolean).join(" · ")}</div>
              </div>
              <div className="text-end text-xs text-zinc-600">
                <div>
                  {t("soldFor")}: <Money amount={l.agreedUnitPrice} />
                </div>
                {l.unitCost !== null && (
                  <div className="font-semibold text-zinc-900">
                    {t("unitCost")}: <Money amount={l.unitCost} />
                  </div>
                )}
              </div>
            </div>
          ))}
        </Card>
      </section>

      {po.totalCost !== null && manages && <FactoryPayments po={po} />}

      <Card className="mt-5 ms-auto max-w-sm p-4">
        <dl className="space-y-1.5 text-sm">
          <div className="flex justify-between"><dt className="text-zinc-600">{t("sellingTotal")}</dt><dd><Money amount={po.sellingTotal} /></dd></div>
          {po.totalCost !== null && (
            <>
              <div className="flex justify-between"><dt className="text-zinc-600">{t("totalCost")}</dt><dd><Money amount={po.totalCost} /></dd></div>
              <div className="flex justify-between border-t border-black/5 pt-2 font-semibold"><dt>{t("margin")}</dt><dd><Money amount={po.sellingTotal - po.totalCost} /></dd></div>
            </>
          )}
          {po.approvedBy && <p className="pt-2 text-xs text-zinc-500">{t("approvedBy", { name: po.approvedBy })}</p>}
          {po.note && (
            <div className="pt-2">
              <dt className="text-zinc-600">{t("note")}</dt>
              <dd>{po.note}</dd>
            </div>
          )}
        </dl>
      </Card>
    </>
  );
}

/** A Manager enters the factory cost per piece for every line, then approves. */
function ApproveForm({ po, onSave, onCancel }: { po: PurchaseOrderDto; onSave: (lines: { id: string; unitCost: number }[]) => Promise<unknown>; onCancel: () => void }) {
  const t = useTranslations("poDetail");
  const [costs, setCosts] = useState<Record<string, string>>({});
  const costOf = (id: string) => parseAmount(costs[id] ?? "") ?? 0;
  const total = po.lines.reduce((s, l) => s + costOf(l.id) * l.quantity, 0);
  return (
    <SaveForm
      title={t("approveTitle")}
      canSave={po.lines.every((l) => costOf(l.id) > 0)}
      saveText={t("approve")}
      onCancel={onCancel}
      onSave={() => onSave(po.lines.map((l) => ({ id: l.id, unitCost: costOf(l.id) })))}
    >
      <ul className="space-y-3">
        {po.lines.map((l) => (
          <li key={l.id} className="flex flex-wrap items-center justify-between gap-2 text-sm">
            <span className="min-w-0">
              {l.itemName} × {l.quantity}
              <span className="block text-xs text-zinc-500">
                {t("soldFor")}: <Money amount={l.agreedUnitPrice} />
              </span>
            </span>
            <input
              inputMode="numeric"
              aria-label={t("costFor", { item: l.itemName })}
              value={costs[l.id] ?? ""}
              onChange={(e) => setCosts((c) => ({ ...c, [l.id]: e.target.value }))}
              className="min-h-11 w-36 rounded-xl border border-black/10 px-3 text-end font-semibold tabular-nums"
            />
          </li>
        ))}
      </ul>
      <dl className="mt-3 space-y-1 border-t border-black/5 pt-2 text-sm">
        <div className="flex justify-between font-semibold"><dt>{t("totalCost")}</dt><dd><Money amount={total} /></dd></div>
        {total > 0 && <div className="flex justify-between text-zinc-600"><dt>{t("margin")}</dt><dd><Money amount={po.sellingTotal - total} /></dd></div>}
      </dl>
    </SaveForm>
  );
}

/** Change the factory, date or note. A rejected factory order is sent again for approval. */
function EditForm({
  po,
  resend,
  onSave,
  onCancel,
}: {
  po: PurchaseOrderDto;
  resend: boolean;
  onSave: (json: unknown) => Promise<unknown>;
  onCancel: () => void;
}) {
  const t = useTranslations("poDetail");
  const tn = useTranslations("newPo");
  const format = useFormatter();
  const factories = useApiQuery<FactoryDto[]>("/api/factories").data ?? [];
  const [factoryId, setFactoryId] = useState(po.factoryId);
  const [expected, setExpected] = useState(po.expectedDate);
  const [note, setNote] = useState(po.note ?? "");
  return (
    <SaveForm
      title={t("editTitle")}
      canSave={factoryId !== "" && expected !== "" && !isPastDate(expected, po.expectedDate)}
      saveText={resend ? t("resend") : t("save")}
      onCancel={onCancel}
      onSave={() => onSave({ factoryId, expectedDate: expected, note, version: po.version })}
    >
      <label className="mb-3 block text-sm">
        <span className="mb-1 block font-semibold">{tn("factory")} *</span>
        <select className={inputClass} value={factoryId} onChange={(e) => setFactoryId(e.target.value)}>
          {!factories.some((f) => f.id === po.factoryId) && <option value={po.factoryId}>{po.factoryName}</option>}
          {factories.map((f) => (
            <option key={f.id} value={f.id}>{f.name} — {f.city}</option>
          ))}
        </select>
      </label>
      <label className="mb-3 block text-sm">
        <span className="mb-1 block font-semibold">{tn("expected")} *</span>
        <FutureDateInput
          value={expected}
          onChange={setExpected}
          keep={po.expectedDate}
          warning={
            isAfterPromised(expected, po.promisedDelivery)
              ? tn("afterPromised", { date: format.dateTime(new Date(`${po.promisedDelivery}T00:00:00`), { dateStyle: "medium" }) })
              : null
          }
        />
      </label>
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{tn("note")}</span>
        <input className={inputClass} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </SaveForm>
  );
}

/** What has been paid to the factory for this factory order; Manager/Admin pay and reverse here. */
function FactoryPayments({ po }: { po: PurchaseOrderDto }) {
  const t = useTranslations("factoryPay");
  const tpm = useTranslations("paymentMethod");
  const format = useFormatter();
  const { data, reload } = useApiQuery<FactoryPaymentDto[]>(`/api/finance/factory-payments?purchaseOrder=${po.number}`);
  const [panel, setPanel] = useState<{ kind: "pay" } | { kind: "reverse"; payment: FactoryPaymentDto } | null>(null);
  const payments = data ?? [];
  const paid = payments.filter((p) => !p.isReversed).reduce((s, p) => s + p.amount, 0);
  const left = (po.totalCost ?? 0) - paid;
  const done = () => {
    setPanel(null);
    reload();
  };

  return (
    <section className="mt-5" aria-label={t("title")}>
      <div className="mb-3 flex flex-wrap items-center justify-between gap-2">
        <h2 className="font-semibold text-brand-900">{t("title")}</h2>
        {left > 0 && po.status !== "cancelled" && (
          <Button variant="secondary" onClick={() => setPanel({ kind: "pay" })}>
            <Banknote className="size-4" /> {t("pay")}
          </Button>
        )}
      </div>
      {panel?.kind === "pay" && <PayFactory po={po} left={left} onCancel={() => setPanel(null)} onDone={done} />}
      {panel?.kind === "reverse" && (
        <ReasonForm
          title={t("reverseTitle", { number: panel.payment.number })}
          hint={t("reverseHint")}
          confirm={t("reverseLabel", { number: panel.payment.number })}
          onCancel={() => setPanel(null)}
          onSave={(reason) => api(`/api/finance/factory-payments/${panel.payment.id}/reverse`, { method: "POST", json: { reason } }).then(done)}
        />
      )}
      <Card className="divide-y divide-black/5">
        {payments.length === 0 && <p className="p-4 text-sm text-zinc-600">{t("none")}</p>}
        {payments.map((p) => (
          <div key={p.id} className="flex flex-wrap items-center justify-between gap-2 p-4 text-sm">
            <div className={p.isReversed ? "text-zinc-400 line-through" : ""}>
              <span className="font-medium">{p.number}</span> · {format.dateTime(new Date(`${p.date}T00:00:00`), { dateStyle: "medium" })} · {tpm(p.method)} · {p.paidBy}
              {p.note && <span className="block text-xs text-zinc-500">{p.note}</span>}
            </div>
            <span className="flex items-center gap-2">
              {p.isReversed && <Badge tone="gray">{t("reversed")}</Badge>}
              <Money amount={p.amount} className="font-semibold" />
              {!p.isReversed && (
                <Button variant="ghost" className="min-h-9 px-2" aria-label={t("reverseLabel", { number: p.number })} onClick={() => setPanel({ kind: "reverse", payment: p })}>
                  <RotateCcw className="size-4" />
                </Button>
              )}
            </span>
          </div>
        ))}
        {payments.length > 0 && (
          <div className="flex justify-between p-4 text-sm font-semibold">
            <span>{t("paid")}</span>
            <Money amount={paid} />
          </div>
        )}
      </Card>
    </section>
  );
}

function PayFactory({ po, left, onDone, onCancel }: { po: PurchaseOrderDto; left: number; onDone: () => void; onCancel: () => void }) {
  const t = useTranslations("factoryPay");
  const format = useFormatter();
  const [amountText, setAmountText] = useState("");
  const [method, setMethod] = useState<PaymentMethod>("bank");
  const [note, setNote] = useState("");
  const amount = parseAmount(amountText);
  return (
    <SaveForm
      title={t("payTitle", { factory: po.factoryName, number: po.number })}
      hint={t("payHint", { amount: format.number(left) })}
      canSave={amount !== null && amount > 0 && amount <= left}
      saveText={t("save")}
      onCancel={onCancel}
      onSave={() => api("/api/finance/factory-payments", { method: "POST", json: { purchaseOrderNumber: po.number, amount, method, note } }).then(onDone)}
      messages={{ moreThanOrder: t("moreThanOrder") }}
    >
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{t("amount")} *</span>
        <input inputMode="numeric" className={`${inputClass} font-semibold tabular-nums`} value={amountText} onChange={(e) => setAmountText(e.target.value)} />
      </label>
      {amount !== null && amount > left && <p className="mt-1 text-xs text-red-700">{t("moreThanOrder")}</p>}
      <PaymentMethodPicker value={method} onChange={setMethod} noCard />
      <label className="mt-3 block text-sm">
        <span className="mb-1 block font-semibold">{t("note")}</span>
        <input className={inputClass} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </SaveForm>
  );
}
