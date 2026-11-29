"use client";

import { ArrowLeft, Ban, CalendarPlus, Factory, FileText, HandCoins, RotateCcw, Truck, Undo2 } from "lucide-react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { ReasonForm, SaveForm } from "@/components/InlineForm";
import { PaymentMethodPicker } from "@/components/PaymentMethodPicker";
import { OrderStatusBadge, PaymentStatusBadge, PoStatusBadge } from "@/components/StatusBadge";
import { Badge, Button, Card, LinkButton, LoadState, Money, PageHeader } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { PaymentMethod, SaleOrderDto, SalePaymentDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { discountOf, groupLines } from "@/lib/sale-orders";
import { useCan } from "@/lib/session";

type Panel = { kind: "payment" } | { kind: "refund" } | { kind: "cancel" } | { kind: "reverse"; entry: SalePaymentDto } | null;

export function OrderDetail() {
  const t = useTranslations("orderDetail");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const number = useSearchParams().get("number") ?? "";
  const { data: so, error, loading, reload } = useApiQuery<SaleOrderDto>(number ? `/api/sale-orders/${encodeURIComponent(number)}` : null);

  if (!so) {
    if (!number || (error && errorKey(error) === "notFound")) {
      return (
        <Card className="p-6 text-center">
          <p className="mb-4 text-sm text-zinc-600">{t("notFound", { number })}</p>
          <LinkButton href="/orders">{t("backToOrders")}</LinkButton>
        </Card>
      );
    }
    return <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />;
  }
  return <Detail so={so} reload={reload} />;
}

function Detail({ so, reload }: { so: SaleOrderDto; reload: () => void }) {
  const t = useTranslations("orderDetail");
  const tc = useTranslations("common");
  const tpm = useTranslations("paymentMethod");
  const format = useFormatter();
  // A Salesman sees only the agreed selling prices: no catalogue prices or discounts.
  const seesPrices = useCan("catalog.prices");
  const manages = useCan("operations.manage");
  const [panel, setPanel] = useState<Panel>(null);

  const date = (d: string) => format.dateTime(new Date(`${d}T00:00:00`), { dateStyle: "medium" });
  const when = (d: string) => format.dateTime(new Date(d), { dateStyle: "medium", timeStyle: "short" });
  const discount = discountOf(so.lines);
  const cancelled = so.status === "cancelled";
  const isOpen = !["delivered", "closed", "cancelled"].includes(so.status);
  const canCancel = manages && isOpen;
  // Items not yet on a factory order can be ordered (one Sale Order can go to several factories).
  const canOrder = isOpen && so.lines.some((l) => l.purchaseOrderNumber === null);
  const done = () => {
    setPanel(null);
    reload();
  };

  return (
    <>
      <Link href="/orders" className="mb-3 inline-flex min-h-10 items-center gap-1 text-sm font-medium text-brand-700">
        <ArrowLeft className="size-4 rtl:rotate-180" /> {t("backToOrders")}
      </Link>
      <PageHeader
        title={t("title", { number: so.number })}
        subtitle={t("subtitle", { customer: so.customerName, date: date(so.orderDate), salesman: so.salesmanName })}
        actions={
          <span className="flex flex-wrap gap-2">
            {/* A plain link: the API sends the PDF to download or open. */}
            <a
              href={`/api/sale-orders/${so.number}/invoice`}
              target="_blank"
              rel="noreferrer"
              className="inline-flex min-h-11 items-center gap-2 rounded-xl px-4 text-sm font-semibold text-brand-800 hover:bg-brand-50"
            >
              <FileText className="size-4" /> {t("invoice")}
            </a>
            {manages && so.status === "received" && (
              <LinkButton href={`/deliveries/new?so=${so.number}`}>
                <CalendarPlus className="size-4" /> {t("scheduleDelivery")}
              </LinkButton>
            )}
            {canOrder && (
              <LinkButton href={`/factory-orders/new?so=${so.number}`} variant="secondary">
                <Factory className="size-4" /> {t("createPo")}
              </LinkButton>
            )}
            {!cancelled && so.balance > 0 && (
              <Button onClick={() => setPanel({ kind: "payment" })}>
                <HandCoins className="size-4" /> {t("takePayment")}
              </Button>
            )}
            {manages && so.paid > 0 && (
              <Button variant="secondary" onClick={() => setPanel({ kind: "refund" })}>
                <Undo2 className="size-4" /> {t("refund")}
              </Button>
            )}
            {canCancel && (
              <Button variant="ghost" className="text-red-700" onClick={() => setPanel({ kind: "cancel" })}>
                <Ban className="size-4" /> {t("cancel")}
              </Button>
            )}
          </span>
        }
      />

      {so.deliveryNumber && (
        <p role="status" className="mb-4 flex items-center gap-2 rounded-xl bg-brand-50 px-3 py-2 text-sm text-brand-900">
          <Truck className="size-4 shrink-0" />
          {manages ? (
            <Link href={`/deliveries/view?number=${so.deliveryNumber}`} className="font-medium underline">
              {so.deliveryStatus === "delivered" ? t("deliveryDone", { number: so.deliveryNumber }) : t("deliveryScheduled", { number: so.deliveryNumber, date: date(so.deliveryScheduledFor!) })}
            </Link>
          ) : so.deliveryStatus === "delivered" ? (
            t("deliveryDone", { number: so.deliveryNumber })
          ) : (
            t("deliveryScheduled", { number: so.deliveryNumber, date: date(so.deliveryScheduledFor!) })
          )}
        </p>
      )}

      {cancelled && (
        <p role="status" className="mb-4 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
          {t("cancelled", { reason: so.cancelReason ?? "" })}
        </p>
      )}

      {panel?.kind === "payment" && (
        <MoneyForm
          title={t("paymentTitle")}
          max={so.balance}
          maxError={t("moreThanBalance")}
          noteLabel={t("noteLabel")}
          onCancel={() => setPanel(null)}
          onSave={(m) => api(`/api/sale-orders/${so.number}/payments`, { method: "POST", json: m }).then(done)}
        />
      )}
      {panel?.kind === "refund" && (
        <MoneyForm
          title={t("refundTitle")}
          hint={t("refundHint", { amount: format.number(so.paid) })}
          max={so.paid}
          maxError={t("moreThanPaid")}
          noteLabel={t("reasonLabel")}
          noteRequired
          onCancel={() => setPanel(null)}
          onSave={(m) => api(`/api/sale-orders/${so.number}/refunds`, { method: "POST", json: m }).then(done)}
        />
      )}
      {panel?.kind === "cancel" && (
        <ReasonForm
          title={t("cancelTitle")}
          hint={t("cancelHint")}
          confirm={t("confirmCancel")}
          onCancel={() => setPanel(null)}
          onSave={(reason) => api(`/api/sale-orders/${so.number}/cancel`, { method: "POST", json: { reason, version: so.version } }).then(done)}
        />
      )}
      {panel?.kind === "reverse" && (
        <ReasonForm
          title={t("reverseTitle", { number: panel.entry.number })}
          hint={t("reverseHint")}
          confirm={t("reverse")}
          onCancel={() => setPanel(null)}
          onSave={(reason) =>
            api(`/api/sale-orders/${so.number}/payments/${panel.entry.id}/reverse`, { method: "POST", json: { reason } }).then(done)
          }
        />
      )}

      <div className="mb-5 grid grid-cols-2 gap-3 lg:grid-cols-4">
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{t("status")}</div>
          <div className="mt-1"><OrderStatusBadge status={so.status} /></div>
        </Card>
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{t("payment")}</div>
          <div className="mt-1"><PaymentStatusBadge status={so.paymentStatus} /></div>
        </Card>
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{t("delivery")}</div>
          <div className="font-semibold">{date(so.deliveryDate)}</div>
        </Card>
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{tc("balance")}</div>
          <Money amount={so.balance} className="font-semibold" />
        </Card>
      </div>

      <div className="grid grid-cols-[minmax(0,1fr)] gap-5 lg:grid-cols-[minmax(0,1fr)_22rem]">
        <section aria-label={t("lines")}>
          <h2 className="mb-3 font-semibold text-brand-900">{t("lines")}</h2>
          <div className="space-y-3">
            {groupLines(so.lines).map((g) => (
              <Card key={g.group} className="p-4">
                <div className="flex items-baseline justify-between gap-3">
                  <div className="min-w-0">
                    <h3 className="font-medium">{g.title}</h3>
                    {(g.designCode || g.options) && <p className="text-xs text-zinc-500">{[g.designCode, g.options].filter(Boolean).join(" · ")}</p>}
                  </div>
                  <Money amount={g.total} className="shrink-0 font-semibold" />
                </div>
                <ul className="mt-2 divide-y divide-black/5 text-sm">
                  {g.lines.map((l) => (
                    <li key={l.id} className="flex items-baseline justify-between gap-3 py-1.5">
                      <span className="min-w-0">
                        {l.itemName} <span className="text-zinc-500">× {l.quantity}</span>
                        <span className="mt-0.5 flex flex-wrap items-center gap-1.5 text-xs">
                          {l.purchaseOrderNumber === null ? (
                            <Badge tone="amber">{t("notOrdered")}</Badge>
                          ) : (
                            <>
                              <Link href={`/factory-orders/view?number=${l.purchaseOrderNumber}`} className="font-medium text-brand-700" aria-label={`${t("factoryOrder")} ${l.purchaseOrderNumber}`}>
                                {l.purchaseOrderNumber}
                              </Link>
                              {l.purchaseOrderStatus && <PoStatusBadge status={l.purchaseOrderStatus} />}
                            </>
                          )}
                          {l.unitCost !== null && <span className="text-zinc-500">{t("costEach", { amount: format.number(l.unitCost) })}</span>}
                        </span>
                      </span>
                      <span className="inline-flex shrink-0 flex-col items-end">
                        <span className="text-xs text-zinc-500">
                          <Money amount={l.agreedUnitPrice} /> {t("each")}
                        </span>
                        {seesPrices && l.listUnitPrice !== null && l.agreedUnitPrice < l.listUnitPrice && (
                          <s className="text-xs text-zinc-400"><Money amount={l.listUnitPrice} /></s>
                        )}
                      </span>
                    </li>
                  ))}
                </ul>
              </Card>
            ))}
          </div>
        </section>

        <div className="space-y-5">
          <Card className="p-4">
            <dl className="space-y-1.5 text-sm">
              {seesPrices && so.listTotal !== null && discount > 0 && (
                <>
                  <div className="flex justify-between"><dt className="text-zinc-600">{t("catalogPrice")}</dt><dd><Money amount={so.listTotal} /></dd></div>
                  <div className="flex justify-between"><dt className="text-zinc-600">{t("discount")}</dt><dd><Money amount={discount} /></dd></div>
                </>
              )}
              <div className="flex justify-between font-semibold"><dt>{t("orderTotal")}</dt><dd><Money amount={so.total} /></dd></div>
              <div className="flex justify-between"><dt className="text-zinc-600">{t("received")}</dt><dd><Money amount={so.paid} /></dd></div>
              <div className="flex justify-between border-t border-black/5 pt-2 font-semibold"><dt>{tc("balance")}</dt><dd><Money amount={so.balance} /></dd></div>
              {so.factoryCost !== null && (
                <>
                  <div className="flex justify-between border-t border-black/5 pt-2"><dt className="text-zinc-600">{t("factoryCost")}</dt><dd><Money amount={so.factoryCost} /></dd></div>
                  <div className="flex justify-between font-semibold">
                    <dt>{t("margin")}</dt>
                    <dd>{so.margin === null ? <span className="text-xs font-normal text-zinc-500">{t("marginPending")}</span> : <Money amount={so.margin} />}</dd>
                  </div>
                </>
              )}
            </dl>
          </Card>
          <Card className="p-4">
            <dl className="space-y-1.5 text-sm">
              <div><dt className="text-zinc-600">{t("phone")}</dt><dd>{so.customerPhone}</dd></div>
              {so.customerAddress && <div><dt className="text-zinc-600">{t("address")}</dt><dd>{so.customerAddress}</dd></div>}
              {so.note && <div><dt className="text-zinc-600">{t("note")}</dt><dd>{so.note}</dd></div>}
            </dl>
          </Card>
        </div>
      </div>

      <section className="mt-6" aria-label={t("payments")}>
        <h2 className="mb-3 font-semibold text-brand-900">{t("payments")}</h2>
        {so.payments.length === 0 ? (
          <Card className="p-4 text-sm text-zinc-600">{t("noPayments")}</Card>
        ) : (
          <Card className="divide-y divide-black/5">
            {so.payments.map((p) => (
              <div key={p.id} className="flex flex-wrap items-center justify-between gap-x-4 gap-y-1 p-4 text-sm">
                <div className="min-w-0">
                  <div className="flex flex-wrap items-center gap-2 font-medium">
                    {p.number} · {t(`kinds.${p.kind}`)} {p.isReversed && <Badge tone="gray">{t("reversed")}</Badge>}
                  </div>
                  <div className="text-xs text-zinc-500">
                    {[when(p.at), tpm(p.method), p.takenBy].join(" · ")}
                  </div>
                  {p.note && <div className="text-xs text-zinc-600">{p.note}</div>}
                </div>
                <div className="flex items-center gap-2">
                  <span className={`font-semibold tabular-nums ${p.direction < 0 ? "text-red-700" : ""}`}>
                    {p.direction < 0 ? "− " : ""}
                    <Money amount={p.amount} />
                  </span>
                  {manages && p.kind !== "reversal" && !p.isReversed && (
                    <Button
                      variant="ghost"
                      className="min-h-9 px-2"
                      aria-label={t("reverseLabel", { number: p.number })}
                      onClick={() => setPanel({ kind: "reverse", entry: p })}
                    >
                      <RotateCcw className="size-4" />
                    </Button>
                  )}
                </div>
              </div>
            ))}
          </Card>
        )}
      </section>
    </>
  );
}

/** An inline form for money in or out: amount, method and a note (or reason). */
function MoneyForm({
  title,
  hint,
  max,
  maxError,
  noteLabel,
  noteRequired = false,
  onSave,
  onCancel,
}: {
  title: string;
  hint?: string;
  max: number;
  maxError: string;
  noteLabel: string;
  noteRequired?: boolean;
  onSave: (m: { method: PaymentMethod; amount: number; note: string }) => Promise<unknown>;
  onCancel: () => void;
}) {
  const t = useTranslations("orderDetail");
  const te = useTranslations("errors");
  const [amountText, setAmountText] = useState("");
  const [method, setMethod] = useState<PaymentMethod>("cash");
  const [note, setNote] = useState("");
  const amount = parseAmount(amountText);
  const tooMuch = amount !== null && amount > max;
  const valid = amount !== null && amount > 0 && !tooMuch && (!noteRequired || note.trim() !== "");

  return (
    <SaveForm
      title={title}
      hint={hint}
      canSave={valid}
      onCancel={onCancel}
      onSave={() => onSave({ method, amount: amount ?? 0, note })}
      saveText={t("save")}
      messages={{ moreThanBalance: t("moreThanBalance"), moreThanPaid: t("moreThanPaid") }}
    >
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{t("amountLabel")} *</span>
        <input
          inputMode="numeric"
          value={amountText}
          onChange={(e) => setAmountText(e.target.value)}
          className="min-h-11 w-full rounded-xl border border-black/10 px-3 font-semibold tabular-nums"
        />
      </label>
      {tooMuch && <p className="mt-1 text-xs text-red-700">{maxError}</p>}
      {amountText !== "" && amount === null && <p className="mt-1 text-xs text-red-700">{te("invalidAmount")}</p>}
      <PaymentMethodPicker value={method} onChange={setMethod} />
      <label className="mt-4 block text-sm">
        <span className="mb-1 block font-semibold">{noteLabel}{noteRequired && " *"}</span>
        <input value={note} onChange={(e) => setNote(e.target.value)} className="min-h-11 w-full rounded-xl border border-black/10 px-3" />
      </label>
    </SaveForm>
  );
}
