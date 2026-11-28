"use client";

import { Plus } from "lucide-react";
import Link from "next/link";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { PoStatusBadge } from "@/components/StatusBadge";
import { Card, LinkButton, LoadState, Money, PageHeader, PrototypeNote } from "@/components/ui";
import { errorKey, useApiQuery } from "@/lib/api";
import type { PurchaseOrderDto } from "@/lib/api-types";
import { useCan } from "@/lib/session";

const filters = ["all", "pendingApproval", "late", "ordered", "inProduction", "rejected", "cancelled"] as const;

export default function FactoryOrdersPage() {
  const t = useTranslations("factoryOrders");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const format = useFormatter();
  // Manager and Admin see every factory order and its cost; a Salesman only their own, without costs.
  const manages = useCan("operations.manage");
  const seesCosts = useCan("catalog.prices");
  const [filter, setFilter] = useState<(typeof filters)[number]>("all");
  const { data, error, loading, reload } = useApiQuery<PurchaseOrderDto[]>(`/api/purchase-orders${filter === "all" ? "" : `?status=${filter}`}`);
  const waiting = useApiQuery<PurchaseOrderDto[]>(manages ? "/api/purchase-orders?status=pendingApproval" : null).data ?? [];
  const date = (d: string) => format.dateTime(new Date(`${d}T00:00:00`), { dateStyle: "medium" });

  return (
    <>
      <PageHeader
        title={manages ? t("title") : t("myTitle")}
        subtitle={t("subtitle")}
        actions={
          <LinkButton href="/factory-orders/new">
            <Plus className="size-4" /> {t("new")}
          </LinkButton>
        }
      />
      {manages && waiting.length > 0 && filter !== "pendingApproval" && (
        <Card className="mb-4 flex flex-wrap items-center justify-between gap-2 border-amber-200 bg-amber-50 p-4 text-sm text-amber-900">
          <span>{t("waitingCount", { count: waiting.length })}</span>
          <button type="button" className="min-h-10 font-semibold underline" onClick={() => setFilter("pendingApproval")}>
            {t("filters.pendingApproval")}
          </button>
        </Card>
      )}
      <div role="group" aria-label={t("filterLabel")} className="mb-4 flex gap-2 overflow-x-auto pb-1">
        {filters.map((f) => (
          <button
            key={f}
            type="button"
            aria-pressed={filter === f}
            onClick={() => setFilter(f)}
            className={`min-h-10 shrink-0 rounded-full px-4 text-sm font-medium ${filter === f ? "bg-brand-700 text-white" : "border border-black/10 bg-white"}`}
          >
            {t(`filters.${f}`)}
          </button>
        ))}
      </div>
      {data === undefined ? (
        <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />
      ) : (
        <ResponsiveTable
          rows={data}
          rowKey={(p) => p.id}
          empty={t("empty")}
          columns={[
            {
              key: "number",
              label: t("number"),
              render: (p) => (
                <Link href={`/factory-orders/view?number=${p.number}`} className="font-medium text-brand-700 underline-offset-2 hover:underline">
                  {p.number}
                </Link>
              ),
            },
            { key: "factory", label: t("factory"), primary: true, render: (p) => p.factoryName },
            {
              key: "forOrder",
              label: t("forOrder"),
              render: (p) => (
                <Link href={`/orders/view?number=${p.saleOrderNumber}`} className="font-medium text-brand-700 underline-offset-2 hover:underline">
                  {p.saleOrderNumber}
                </Link>
              ),
            },
            { key: "items", label: t("items"), render: (p) => <span className="text-zinc-600">{p.items}</span> },
            { key: "expected", label: t("expected"), render: (p) => date(p.expectedDate) },
            ...(seesCosts
              ? [{ key: "cost", label: t("cost"), align: "end" as const, render: (p: PurchaseOrderDto) => (p.totalCost === null ? "—" : <Money amount={p.totalCost} />) }]
              : []),
            {
              key: "status",
              label: t("status"),
              render: (p) => (
                <span className="inline-flex flex-wrap gap-1">
                  <PoStatusBadge status={p.status} />
                  {p.isLate && <PoStatusBadge status="late" />}
                </span>
              ),
            },
          ]}
        />
      )}
      <PrototypeNote>{t("note")}</PrototypeNote>
    </>
  );
}
