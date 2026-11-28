"use client";

import { CalendarPlus } from "lucide-react";
import Link from "next/link";
import { useFormatter, useTranslations } from "next-intl";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { DeliveryStatusBadge } from "@/components/StatusBadge";
import { Badge, Card, LinkButton, LoadState, Money, PageHeader, PrototypeNote } from "@/components/ui";
import { errorKey, useApiQuery } from "@/lib/api";
import type { DeliveryDto, SaleOrderSummaryDto } from "@/lib/api-types";
import { useCan } from "@/lib/session";

/** Sale Orders ready to deliver, scheduled deliveries and finished ones. Manager and Admin. */
export default function DeliveriesPage() {
  const t = useTranslations("deliveries");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const format = useFormatter();
  const allowed = useCan("operations.manage");
  const ready = useApiQuery<SaleOrderSummaryDto[]>(allowed ? "/api/sale-orders?status=received&take=300" : null);
  const upcoming = useApiQuery<DeliveryDto[]>(allowed ? "/api/deliveries?status=scheduled&take=300" : null);
  const done = useApiQuery<DeliveryDto[]>(allowed ? "/api/deliveries?status=delivered&take=50" : null);
  const date = (d: string) => format.dateTime(new Date(`${d}T00:00:00`), { dateStyle: "medium" });

  if (!allowed) return <Card className="p-6 text-center text-sm text-zinc-600">{te("notAllowed")}</Card>;

  const table = (rows: DeliveryDto[], empty: string) => (
    <ResponsiveTable
      rows={rows}
      rowKey={(d) => d.id}
      empty={empty}
      columns={[
        {
          key: "number",
          label: t("number"),
          render: (d) => (
            <Link href={`/deliveries/view?number=${d.number}`} className="font-medium text-brand-700 underline-offset-2 hover:underline">
              {d.number}
            </Link>
          ),
        },
        { key: "date", label: t("date"), render: (d) => date(d.scheduledFor) },
        { key: "customer", label: t("customer"), primary: true, render: (d) => <span className="font-medium">{d.customerName}</span> },
        { key: "order", label: t("order"), render: (d) => d.saleOrderNumber },
        { key: "address", label: t("address"), render: (d) => d.address },
        {
          key: "team",
          label: t("team"),
          render: (d) => (d.team.length === 0 ? <Badge tone="amber">{t("notAssigned")}</Badge> : d.team.map((w) => w.name).join(", ")),
        },
        { key: "collect", label: t("collect"), align: "end", render: (d) => (d.balanceToCollect > 0 ? <Money amount={d.balanceToCollect} /> : "—") },
        { key: "status", label: t("status"), render: (d) => <DeliveryStatusBadge status={d.status} /> },
      ]}
    />
  );

  return (
    <>
      <PageHeader title={t("title")} subtitle={t("subtitle")} />

      <h2 className="mb-3 font-semibold text-brand-900">{t("ready")}</h2>
      {ready.data === undefined ? (
        <LoadState loading={ready.loading} error={ready.error} onRetry={ready.reload} loadingText={tc("loading")} errorText={te(errorKey(ready.error))} retryText={tc("retry")} />
      ) : ready.data.length === 0 ? (
        <Card className="p-4 text-sm text-zinc-600">{t("noneReady")}</Card>
      ) : (
        <Card className="divide-y divide-black/5">
          {ready.data.map((o) => (
            <div key={o.id} className="flex flex-wrap items-center justify-between gap-3 p-4">
              <div className="min-w-0">
                <div className="font-medium">
                  <Link href={`/orders/view?number=${o.number}`} className="text-brand-700">{o.number}</Link> · {o.customerName}
                </div>
                <div className="text-sm text-zinc-500">
                  {o.items} · {t("collect")} <Money amount={o.balance} />
                </div>
              </div>
              <LinkButton href={`/deliveries/new?so=${o.number}`} aria-label={`${t("schedule")} ${o.number}`}>
                <CalendarPlus className="size-4" /> {t("schedule")}
              </LinkButton>
            </div>
          ))}
        </Card>
      )}

      <h2 className="mb-3 mt-6 font-semibold text-brand-900">{t("upcoming")}</h2>
      {upcoming.data === undefined ? (
        <LoadState loading={upcoming.loading} error={upcoming.error} onRetry={upcoming.reload} loadingText={tc("loading")} errorText={te(errorKey(upcoming.error))} retryText={tc("retry")} />
      ) : (
        table(upcoming.data, t("noneUpcoming"))
      )}

      <h2 className="mb-3 mt-6 font-semibold text-brand-900">{t("done")}</h2>
      {done.data === undefined ? (
        <LoadState loading={done.loading} error={done.error} onRetry={done.reload} loadingText={tc("loading")} errorText={te(errorKey(done.error))} retryText={tc("retry")} />
      ) : (
        table(done.data, t("noneDone"))
      )}
      <PrototypeNote>{t("note")}</PrototypeNote>
    </>
  );
}
