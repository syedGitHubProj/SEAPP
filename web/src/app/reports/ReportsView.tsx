"use client";

import { FileSpreadsheet, FileText } from "lucide-react";
import Link from "next/link";
import { useFormatter, useTranslations } from "next-intl";
import { useState, type ReactNode } from "react";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { OrderStatusBadge, PoStatusBadge } from "@/components/StatusBadge";
import { Badge, Card, LoadState, Money, PageHeader } from "@/components/ui";
import { errorKey, useApiQuery } from "@/lib/api";
import type {
  AmountRow,
  BalanceSheetDto,
  CommissionReportDto,
  OrderProfitDto,
  PayablesDto,
  ProfitLossDto,
  PurchasesReportDto,
  ReceivablesDto,
  SalesReportDto,
} from "@/lib/api-types";
import { businessToday, periodRange, type PeriodKind } from "@/lib/dates";
import { useCan } from "@/lib/session";

export const REPORTS = ["profit-loss", "balance-sheet", "sales", "purchases", "receivables", "payables", "order-profit", "commission"] as const;
export type ReportKind = (typeof REPORTS)[number];

/** Reports that cover a range of dates; the rest are "as of" a date or right now. */
const RANGED: ReportKind[] = ["profit-loss", "sales", "purchases", "order-profit", "commission"];
const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";

/** All the reports on one page (Manager and Admin): pick a report and the dates, download as Excel or PDF. */
export function ReportsView({ initial }: { initial: ReportKind }) {
  const t = useTranslations("reports");
  const te = useTranslations("errors");
  const allowed = useCan("operations.manage");
  const [kind, setKind] = useState<ReportKind>(initial);
  const [period, setPeriod] = useState<PeriodKind | "custom">("month");
  const [custom, setCustom] = useState(periodRange("month"));
  const [onDate, setOnDate] = useState(businessToday());

  if (!allowed) return <Card className="p-6 text-center text-sm text-zinc-600">{te("notAllowed")}</Card>;

  const range = period === "custom" ? custom : periodRange(period);
  const ranged = RANGED.includes(kind);
  const query = ranged ? `from=${range.from}&to=${range.to}` : kind === "balance-sheet" ? `date=${onDate}` : "";
  const exportUrl = (format: "xlsx" | "pdf") => `/api/reports/${kind}/export?format=${format}${query ? `&${query}` : ""}`;

  return (
    <>
      <PageHeader
        title={t("title")}
        subtitle={t("subtitle")}
        actions={
          <span className="flex gap-2">
            <a href={exportUrl("xlsx")} className="inline-flex min-h-11 items-center gap-2 rounded-xl border border-brand-700/30 bg-white px-4 text-sm font-semibold text-brand-800 hover:bg-brand-50">
              <FileSpreadsheet className="size-4" /> {t("excel")}
            </a>
            <a href={exportUrl("pdf")} className="inline-flex min-h-11 items-center gap-2 rounded-xl border border-brand-700/30 bg-white px-4 text-sm font-semibold text-brand-800 hover:bg-brand-50">
              <FileText className="size-4" /> {t("pdf")}
            </a>
          </span>
        }
      />

      <div role="group" aria-label={t("title")} className="mb-4 flex gap-2 overflow-x-auto pb-1">
        {REPORTS.map((k) => (
          <button
            key={k}
            type="button"
            aria-pressed={kind === k}
            onClick={() => setKind(k)}
            className={`min-h-10 shrink-0 rounded-full px-4 text-sm font-medium ${kind === k ? "bg-brand-700 text-white" : "border border-black/10 bg-white"}`}
          >
            {t(`kinds.${k}`)}
          </button>
        ))}
      </div>

      {ranged && (
        <div className="mb-5 flex flex-wrap items-end gap-3">
          <div role="group" aria-label={t("from")} className="flex flex-wrap gap-2">
            {(["week", "month", "year", "custom"] as const).map((p) => (
              <button
                key={p}
                type="button"
                aria-pressed={period === p}
                onClick={() => setPeriod(p)}
                className={`min-h-10 rounded-xl px-3 text-sm font-medium ${period === p ? "bg-brand-100 text-brand-900 ring-1 ring-brand-700" : "border border-black/10 bg-white"}`}
              >
                {t(`periods.${p}`)}
              </button>
            ))}
          </div>
          {period === "custom" && (
            <>
              <label className="text-sm">
                <span className="mb-1 block font-medium">{t("from")}</span>
                <input type="date" className={inputClass} value={custom.from} onChange={(e) => e.target.value && setCustom((c) => ({ ...c, from: e.target.value }))} />
              </label>
              <label className="text-sm">
                <span className="mb-1 block font-medium">{t("to")}</span>
                <input type="date" className={inputClass} value={custom.to} onChange={(e) => e.target.value && setCustom((c) => ({ ...c, to: e.target.value }))} />
              </label>
            </>
          )}
        </div>
      )}
      {kind === "balance-sheet" && (
        <label className="mb-5 block max-w-xs text-sm">
          <span className="mb-1 block font-medium">{t("onDate")}</span>
          <input type="date" className={inputClass} value={onDate} onChange={(e) => e.target.value && setOnDate(e.target.value)} />
        </label>
      )}

      <Report key={`${kind}?${query}`} kind={kind} query={query} />
    </>
  );
}

function Report({ kind, query }: { kind: ReportKind; query: string }) {
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const { data, error, loading, reload } = useApiQuery<unknown>(`/api/reports/${kind}${query ? `?${query}` : ""}`);
  if (data === undefined)
    return <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />;
  switch (kind) {
    case "profit-loss":
      return <ProfitLoss r={data as ProfitLossDto} />;
    case "balance-sheet":
      return <BalanceSheet r={data as BalanceSheetDto} />;
    case "sales":
      return <Sales r={data as SalesReportDto} />;
    case "purchases":
      return <Purchases r={data as PurchasesReportDto} />;
    case "receivables":
      return <Receivables r={data as ReceivablesDto} />;
    case "payables":
      return <Payables r={data as PayablesDto} />;
    case "order-profit":
      return <OrderProfit r={data as OrderProfitDto} />;
    case "commission":
      return <Commission r={data as CommissionReportDto} />;
  }
}

function Line({ label, amount, strong, negative, testId }: { label: ReactNode; amount: number; strong?: boolean; negative?: boolean; testId?: string }) {
  return (
    <div className={`flex justify-between gap-3 px-4 py-2.5 ${strong ? "bg-brand-50 font-semibold" : ""}`} data-testid={testId}>
      <span className={strong ? "" : "text-zinc-700"}>{label}</span>
      <span className={negative ? "text-red-700" : ""}>
        {negative && "("}
        <Money amount={amount} />
        {negative && ")"}
      </span>
    </div>
  );
}

function Stat({ label, children }: { label: string; children: ReactNode }) {
  return (
    <Card className="p-4">
      <div className="text-sm text-zinc-600">{label}</div>
      <div className="text-lg font-semibold">{children}</div>
    </Card>
  );
}

function ProfitLoss({ r }: { r: ProfitLossDto }) {
  const t = useTranslations("reports");
  return (
    <div className="grid grid-cols-[minmax(0,1fr)] gap-5 lg:grid-cols-[minmax(0,1fr)_18rem]">
      <Card className="divide-y divide-black/5 overflow-hidden">
        <Line label={t("sales")} amount={r.sales} />
        <Line label={t("cogs")} amount={r.costOfSales} negative />
        <Line label={t("grossProfit")} amount={r.grossProfit} strong />
        {r.expenses.map((e) => (
          <Line key={e.name} label={e.name} amount={e.amount} negative />
        ))}
        <Line label={t("totalExpenses")} amount={r.totalExpenses} negative />
        <Line label={t("netOperatingProfit")} amount={r.netOperatingProfit} strong testId="net-profit" />
      </Card>
      <div className="grid h-fit grid-cols-2 gap-3 lg:grid-cols-1">
        <Stat label={t("grossMargin")}>{r.grossMarginPct}%</Stat>
        <Stat label={t("operatingMargin")}>{r.operatingMarginPct}%</Stat>
      </div>
    </div>
  );
}

function Section({ title, rows, total, totalLabel }: { title: string; rows: AmountRow[]; total: number; totalLabel: string }) {
  return (
    <Card className="divide-y divide-black/5 overflow-hidden">
      <h2 className="px-4 py-2.5 font-semibold text-brand-900">{title}</h2>
      {rows.map((r) => (
        <Line key={r.name} label={r.name} amount={r.amount} />
      ))}
      <Line label={totalLabel} amount={total} strong />
    </Card>
  );
}

function BalanceSheet({ r }: { r: BalanceSheetDto }) {
  const t = useTranslations("reports");
  return (
    <>
      <p role="status" className={`mb-4 rounded-xl px-3 py-2 text-sm ${r.balanced ? "bg-brand-50 text-brand-900" : "bg-red-50 text-red-800"}`}>
        {r.balanced ? t("balanced") : t("notBalanced")}
      </p>
      <div className="grid grid-cols-[minmax(0,1fr)] gap-5 lg:grid-cols-2">
        <Section title={t("assets")} rows={r.assets} total={r.totalAssets} totalLabel={t("totalAssets")} />
        <div className="space-y-5">
          <Section title={t("liabilities")} rows={r.liabilities} total={r.totalLiabilities} totalLabel={t("totalLiabilities")} />
          <Section title={t("equity")} rows={r.equity} total={r.totalLiabilities + r.totalEquity} totalLabel={t("liabilitiesAndEquity")} />
        </div>
      </div>
    </>
  );
}

function useDate() {
  const format = useFormatter();
  return (d: string) => format.dateTime(new Date(`${d}T00:00:00`), { dateStyle: "medium" });
}

const orderLink = (number: string) => (
  <Link href={`/orders/view?number=${number}`} className="font-medium text-brand-700 underline-offset-2 hover:underline">
    {number}
  </Link>
);

function Sales({ r }: { r: SalesReportDto }) {
  const t = useTranslations("reports");
  const date = useDate();
  return (
    <>
      <div className="mb-5 grid grid-cols-[minmax(0,1fr)] gap-3 sm:grid-cols-3">
        <Stat label={t("ordersTotal")}><Money amount={r.ordersTotal} /></Stat>
        <Stat label={t("deliveredSales")}><Money amount={r.deliveredSales} /></Stat>
        <Stat label={t("collections")}><Money amount={r.collections} /></Stat>
      </div>
      <ResponsiveTable
        rows={r.orders}
        rowKey={(o) => o.number}
        empty={t("empty")}
        columns={[
          { key: "number", label: t("number"), render: (o) => orderLink(o.number) },
          { key: "date", label: t("date"), render: (o) => date(o.orderDate) },
          { key: "customer", label: t("customer"), primary: true, render: (o) => o.customer },
          { key: "salesman", label: t("salesman"), render: (o) => o.salesman },
          { key: "status", label: t("status"), render: (o) => <OrderStatusBadge status={o.status} /> },
          { key: "total", label: t("total"), align: "end", render: (o) => <Money amount={o.total} /> },
          { key: "balance", label: t("balance"), align: "end", render: (o) => <Money amount={o.balance} /> },
        ]}
      />
    </>
  );
}

function Purchases({ r }: { r: PurchasesReportDto }) {
  const t = useTranslations("reports");
  const date = useDate();
  return (
    <>
      <div className="mb-5 grid grid-cols-[minmax(0,1fr)] gap-3 sm:grid-cols-3">
        <Stat label={t("orderedTotal")}><Money amount={r.orderedTotal} /></Stat>
        <Stat label={t("receivedValue")}><Money amount={r.receivedValue} /></Stat>
        <Stat label={t("paidToFactories")}><Money amount={r.paidToFactories} /></Stat>
      </div>
      <ResponsiveTable
        rows={r.orders}
        rowKey={(o) => o.number}
        empty={t("empty")}
        columns={[
          {
            key: "number",
            label: t("number"),
            render: (o) => (
              <Link href={`/factory-orders/view?number=${o.number}`} className="font-medium text-brand-700">
                {o.number}
              </Link>
            ),
          },
          { key: "date", label: t("date"), render: (o) => date(o.orderDate) },
          { key: "factory", label: t("factory"), primary: true, render: (o) => o.factory },
          { key: "so", label: t("saleOrder"), render: (o) => orderLink(o.saleOrder) },
          { key: "status", label: t("status"), render: (o) => <PoStatusBadge status={o.status} /> },
          { key: "cost", label: t("cost"), align: "end", render: (o) => <Money amount={o.cost} /> },
        ]}
      />
    </>
  );
}

function Receivables({ r }: { r: ReceivablesDto }) {
  const t = useTranslations("reports");
  const date = useDate();
  return (
    <>
      <div className="mb-5 grid grid-cols-2 gap-3">
        <Stat label={t("totalOwedByCustomers")}><Money amount={r.total} /></Stat>
        <Stat label={t("dueNow")}><Money amount={r.dueNow} /></Stat>
      </div>
      <ResponsiveTable
        rows={r.rows}
        rowKey={(o) => o.number}
        empty={t("empty")}
        columns={[
          { key: "number", label: t("number"), render: (o) => orderLink(o.number) },
          { key: "customer", label: t("customer"), primary: true, render: (o) => o.customer },
          { key: "phone", label: t("phone"), render: (o) => o.phone },
          { key: "date", label: t("date"), render: (o) => date(o.orderDate) },
          { key: "status", label: t("status"), render: (o) => (o.delivered ? <Badge tone="amber">{t("deliveredBadge")}</Badge> : <OrderStatusBadge status={o.status} />) },
          { key: "total", label: t("total"), align: "end", render: (o) => <Money amount={o.total} /> },
          { key: "balance", label: t("balance"), align: "end", render: (o) => <Money amount={o.balance} className="font-semibold" /> },
        ]}
      />
    </>
  );
}

function Payables({ r }: { r: PayablesDto }) {
  const t = useTranslations("reports");
  return (
    <>
      <div className="mb-5 grid grid-cols-2 gap-3">
        <Stat label={t("totalOwed")}><Money amount={r.totalOwed} /></Stat>
        <Stat label={t("advances")}><Money amount={r.totalAdvances} /></Stat>
      </div>
      <ResponsiveTable
        rows={r.rows}
        rowKey={(f) => f.factoryId}
        empty={t("empty")}
        columns={[
          { key: "factory", label: t("factory"), primary: true, render: (f) => <span className="font-medium">{f.name}</span> },
          { key: "ordered", label: t("ordered"), align: "end", render: (f) => <Money amount={f.orderedCost} /> },
          { key: "received", label: t("received"), align: "end", render: (f) => <Money amount={f.received} /> },
          { key: "paid", label: t("paid"), align: "end", render: (f) => <Money amount={f.paid} /> },
          { key: "owed", label: t("owed"), align: "end", render: (f) => <Money amount={f.owed} className={f.owed > 0 ? "font-semibold text-red-700" : ""} /> },
        ]}
      />
    </>
  );
}

function OrderProfit({ r }: { r: OrderProfitDto }) {
  const t = useTranslations("reports");
  const date = useDate();
  return (
    <>
      <div className="mb-5 grid grid-cols-2 gap-3 sm:grid-cols-4">
        <Stat label={t("sellingPrice")}><Money amount={r.selling} /></Stat>
        <Stat label={t("factoryCost")}><Money amount={r.factoryCost} /></Stat>
        <Stat label={t("directExpenses")}><Money amount={r.directExpenses} /></Stat>
        <Stat label={t("profit")}><Money amount={r.profit} /></Stat>
      </div>
      <p className="mb-3 text-xs text-zinc-500">{t("orderProfitHint")}</p>
      <ResponsiveTable
        rows={r.rows}
        rowKey={(o) => o.number}
        empty={t("empty")}
        columns={[
          { key: "number", label: t("number"), render: (o) => orderLink(o.number) },
          { key: "date", label: t("deliveredOn"), render: (o) => date(o.deliveredOn) },
          { key: "customer", label: t("customer"), primary: true, render: (o) => o.customer },
          { key: "selling", label: t("sellingPrice"), align: "end", render: (o) => <Money amount={o.selling} /> },
          { key: "cost", label: t("factoryCost"), align: "end", render: (o) => <Money amount={o.factoryCost} /> },
          { key: "direct", label: t("directExpenses"), align: "end", render: (o) => <Money amount={o.directExpenses} /> },
          { key: "profit", label: t("profit"), align: "end", render: (o) => <Money amount={o.profit} className="font-semibold" /> },
          { key: "margin", label: t("margin"), align: "end", render: (o) => `${o.marginPct}%` },
        ]}
      />
    </>
  );
}

function Commission({ r }: { r: CommissionReportDto }) {
  const t = useTranslations("reports");
  const date = useDate();
  return (
    <>
      <div className="mb-5 grid grid-cols-[minmax(0,1fr)] gap-3 sm:grid-cols-3">
        <Stat label={t("commissionEarned")}><Money amount={r.earnedInPeriod} /></Stat>
        <Stat label={t("commissionPaid")}><Money amount={r.paidInPeriod} /></Stat>
        <Stat label={t("commissionOwedNow")}><Money amount={r.owedNow} /></Stat>
      </div>
      <p className="mb-3 text-xs text-zinc-500">{t("commissionHint")}</p>
      {r.rows.length === 0 ? (
        <Card className="p-4 text-sm text-zinc-600">{t("empty")}</Card>
      ) : (
        <div className="space-y-3">
          {r.rows.map((s) => (
            <Card key={s.staffId} className="p-4">
              <div className="flex flex-wrap items-baseline justify-between gap-2">
                <h3 className="font-semibold">
                  {s.name} {s.percent !== null && <span className="text-sm font-normal text-zinc-500">· {s.percent}%</span>}
                  {s.fixed !== null && (
                    <span className="text-sm font-normal text-zinc-500">
                      · <Money amount={s.fixed} /> {t("perOrder")}
                    </span>
                  )}
                </h3>
                <span className="text-sm">
                  {t("owed")}: <Money amount={s.owedNow} className={s.owedNow > 0 ? "font-semibold text-red-700" : "font-semibold"} />
                </span>
              </div>
              <p className="text-xs text-zinc-500">
                {t("commissionEarned")} <Money amount={s.earnedInPeriod} /> · {t("commissionPaid")} <Money amount={s.paidInPeriod} />
              </p>
              {s.orders.length > 0 && (
                <ul className="mt-2 divide-y divide-black/5 text-sm">
                  {s.orders.map((o) => (
                    <li key={o.saleOrderNumber} className="flex flex-wrap justify-between gap-2 py-1.5">
                      <span>
                        {orderLink(o.saleOrderNumber)} · {date(o.earnedOn)} · {o.isFixed ? t("fixed") : <>{o.percent}% {t("of")} <Money amount={o.orderTotal} /></>}
                      </span>
                      <span>
                        <Money amount={o.amount} />
                        {o.outstanding > 0 && (
                          <span className="ms-2 text-xs text-red-700">
                            {t("outstanding")} <Money amount={o.outstanding} />
                          </span>
                        )}
                      </span>
                    </li>
                  ))}
                </ul>
              )}
            </Card>
          ))}
        </div>
      )}
    </>
  );
}
