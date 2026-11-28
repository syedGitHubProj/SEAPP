"use client";

import { PackageCheck } from "lucide-react";
import Link from "next/link";
import { useFormatter, useTranslations } from "next-intl";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { PoStatusBadge } from "@/components/StatusBadge";
import { Badge, Card, LinkButton, LoadState, PageHeader, PrototypeNote } from "@/components/ui";
import { errorKey, useApiQuery } from "@/lib/api";
import type { GoodsReceiptDto, PurchaseOrderDto } from "@/lib/api-types";
import { useCan } from "@/lib/session";

/** Factory orders waiting for goods, and the goods received lately. Manager and Admin. */
export default function ReceivingPage() {
  const t = useTranslations("receiving");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const format = useFormatter();
  const allowed = useCan("operations.manage");
  const awaiting = useApiQuery<PurchaseOrderDto[]>(allowed ? "/api/purchase-orders?status=awaitingGoods&take=300" : null);
  const receipts = useApiQuery<GoodsReceiptDto[]>(allowed ? "/api/goods-receipts?take=50" : null);
  const date = (d: string) => format.dateTime(new Date(`${d}T00:00:00`), { dateStyle: "medium" });

  if (!allowed) return <Card className="p-6 text-center text-sm text-zinc-600">{te("notAllowed")}</Card>;

  return (
    <>
      <PageHeader title={t("title")} subtitle={t("subtitle")} />
      <h2 className="mb-3 font-semibold text-brand-900">{t("awaiting")}</h2>
      {awaiting.data === undefined ? (
        <LoadState loading={awaiting.loading} error={awaiting.error} onRetry={awaiting.reload} loadingText={tc("loading")} errorText={te(errorKey(awaiting.error))} retryText={tc("retry")} />
      ) : awaiting.data.length === 0 ? (
        <Card className="p-4 text-sm text-zinc-600">{t("noneAwaiting")}</Card>
      ) : (
        <Card className="divide-y divide-black/5">
          {[...awaiting.data].sort((a, b) => a.expectedDate.localeCompare(b.expectedDate)).map((p) => (
            <div key={p.id} className="flex flex-wrap items-center justify-between gap-3 p-4">
              <div className="min-w-0">
                <div className="flex flex-wrap items-center gap-2 font-medium">
                  <Link href={`/factory-orders/view?number=${p.number}`} className="text-brand-700">{p.number}</Link>
                  <span>· {p.factoryName}</span>
                  <PoStatusBadge status={p.status} />
                  {p.isLate && <PoStatusBadge status="late" />}
                </div>
                <div className="text-sm text-zinc-500">
                  {p.saleOrderNumber} · {p.items} · {t("expected")} {date(p.expectedDate)}
                </div>
              </div>
              <LinkButton href={`/receiving/new?po=${p.number}`} aria-label={t("receiveFor", { number: p.number })}>
                <PackageCheck className="size-4" /> {t("receive")}
              </LinkButton>
            </div>
          ))}
        </Card>
      )}

      <h2 className="mb-3 mt-6 font-semibold text-brand-900">{t("received")}</h2>
      {receipts.data === undefined ? (
        <LoadState loading={receipts.loading} error={receipts.error} onRetry={receipts.reload} loadingText={tc("loading")} errorText={te(errorKey(receipts.error))} retryText={tc("retry")} />
      ) : (
        <ResponsiveTable
          rows={receipts.data}
          rowKey={(r) => r.id}
          empty={t("noneReceived")}
          columns={[
            { key: "number", label: t("number"), render: (r) => <span className="font-medium">{r.number}</span> },
            { key: "factory", label: t("factory"), primary: true, render: (r) => r.factoryName },
            {
              key: "po",
              label: t("po"),
              render: (r) => (
                <Link href={`/factory-orders/view?number=${r.purchaseOrderNumber}`} className="font-medium text-brand-700">
                  {r.purchaseOrderNumber}
                </Link>
              ),
            },
            { key: "items", label: t("items"), render: (r) => <span className="text-zinc-600">{r.lines.map((l) => (l.quantity > 1 ? `${l.itemName} ×${l.quantity}` : l.itemName)).join(", ")}</span> },
            { key: "date", label: t("date"), render: (r) => date(r.receivedOn) },
            {
              key: "invoice",
              label: t("invoice"),
              render: (r) => (
                <span className="inline-flex flex-wrap items-center justify-end gap-2 md:justify-start">
                  {r.factoryInvoiceNo ?? "—"}
                  {r.invoicePhotoUrl && (
                    <a href={r.invoicePhotoUrl} target="_blank" rel="noreferrer" className="text-sm font-medium text-brand-700 underline">
                      {t("viewPhoto")}
                    </a>
                  )}
                </span>
              ),
            },
            { key: "condition", label: t("condition"), render: (r) => (r.anyDamaged ? <Badge tone="amber">{t("anyDamaged")}</Badge> : <Badge tone="green">{t("allGood")}</Badge>) },
            { key: "by", label: t("receivedBy"), render: (r) => r.receivedBy },
          ]}
        />
      )}
      <PrototypeNote>{t("note")}</PrototypeNote>
    </>
  );
}
