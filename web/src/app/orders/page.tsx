"use client";

import { Plus, Search } from "lucide-react";
import Link from "next/link";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { OrderStatusBadge, PaymentStatusBadge } from "@/components/StatusBadge";
import { Button, LinkButton, LoadState, Money, PageHeader, PrototypeNote } from "@/components/ui";
import { errorKey, useApiQuery } from "@/lib/api";
import type { SaleOrderSummaryDto } from "@/lib/api-types";
import { useCan } from "@/lib/session";

export default function OrdersPage() {
  const t = useTranslations("orders");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const format = useFormatter();
  // Manager and Admin see every Sale Order; a Salesman only their own (the API decides).
  const seesAll = useCan("operations.manage");
  const [text, setText] = useState("");
  const [q, setQ] = useState("");
  const { data, error, loading, reload } = useApiQuery<SaleOrderSummaryDto[]>(`/api/sale-orders${q ? `?q=${encodeURIComponent(q)}` : ""}`);
  const date = (d: string) => format.dateTime(new Date(`${d}T00:00:00`), { dateStyle: "medium" });

  return (
    <>
      <PageHeader
        title={seesAll ? t("title") : t("myTitle")}
        subtitle={t("subtitle")}
        actions={
          <LinkButton href="/catalog">
            <Plus className="size-4" /> {t("newOrder")}
          </LinkButton>
        }
      />
      <form
        role="search"
        className="mb-4 flex gap-2"
        onSubmit={(e) => {
          e.preventDefault();
          setQ(text.trim());
        }}
      >
        <input
          type="search"
          aria-label={t("search")}
          placeholder={t("search")}
          value={text}
          onChange={(e) => setText(e.target.value)}
          className="min-h-11 min-w-0 flex-1 rounded-xl border border-black/10 bg-white px-3 text-sm"
        />
        <Button type="submit" variant="secondary" aria-label={tc("search")}>
          <Search className="size-4" />
        </Button>
      </form>
      {data === undefined ? (
        <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />
      ) : (
        <ResponsiveTable
          rows={data}
          rowKey={(o) => o.id}
          empty={t("empty")}
          columns={[
            {
              key: "number",
              label: t("number"),
              render: (o) => (
                <Link href={`/orders/view?number=${o.number}`} className="font-medium text-brand-700 underline-offset-2 hover:underline">
                  {o.number}
                </Link>
              ),
            },
            { key: "customer", label: t("customer"), primary: true, render: (o) => o.customerName },
            { key: "items", label: t("items"), render: (o) => <span className="text-zinc-600">{o.items}</span> },
            ...(seesAll ? [{ key: "salesman", label: t("salesman"), render: (o: SaleOrderSummaryDto) => o.salesmanName }] : []),
            { key: "delivery", label: t("delivery"), render: (o) => date(o.deliveryDate) },
            { key: "total", label: tc("total"), align: "end", render: (o) => <Money amount={o.total} /> },
            { key: "balance", label: tc("balance"), align: "end", render: (o) => <Money amount={o.balance} /> },
            { key: "payment", label: t("payment"), render: (o) => <PaymentStatusBadge status={o.paymentStatus} /> },
            { key: "status", label: t("status"), render: (o) => <OrderStatusBadge status={o.status} /> },
          ]}
        />
      )}
      <PrototypeNote>{t("note")}</PrototypeNote>
    </>
  );
}
