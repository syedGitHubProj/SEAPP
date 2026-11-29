"use client";

import { CalendarDays, CheckCircle2, Factory, FileText } from "lucide-react";
import { useSearchParams } from "next/navigation";
import { useFormatter, useTranslations } from "next-intl";
import { OrderSteps } from "@/components/OrderFlow";
import { Card, LinkButton, LoadState, Money } from "@/components/ui";
import { errorKey, useApiQuery } from "@/lib/api";
import type { SaleOrderDto } from "@/lib/api-types";
import { orderItemsSummary } from "@/lib/sale-orders";

export function OrderDone() {
  const t = useTranslations("done");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const format = useFormatter();
  const number = useSearchParams().get("number") ?? "";
  const { data: order, error, loading, reload } = useApiQuery<SaleOrderDto>(number ? `/api/sale-orders/${encodeURIComponent(number)}` : null);

  if (!order) {
    if (!number || (error && errorKey(error) === "notFound")) {
      return (
        <Card className="p-6 text-center">
          <p className="mb-4 text-sm text-zinc-600">{t("none")}</p>
          <LinkButton href="/catalog">{t("createAnother")}</LinkButton>
        </Card>
      );
    }
    return <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />;
  }

  return (
    <>
      <OrderSteps current={4} />
      <Card className="mx-auto max-w-lg overflow-hidden">
        <div className="bg-brand-700 px-4 py-8 text-center text-white">
          <CheckCircle2 className="mx-auto mb-3 size-14" />
          <h1 className="text-2xl font-semibold">{t("title")}</h1>
        </div>
        <dl className="space-y-2 p-4 text-sm">
          <div className="flex justify-between"><dt className="text-zinc-600">{t("orderNo")}</dt><dd className="font-semibold">{order.number}</dd></div>
          <div className="flex justify-between"><dt className="text-zinc-600">{t("customer")}</dt><dd>{order.customerName}</dd></div>
          <div className="flex justify-between gap-4">
            <dt className="text-zinc-600">{t("items")}</dt>
            <dd className="text-end">{orderItemsSummary(order.lines)}</dd>
          </div>
          <div className="flex justify-between"><dt className="text-zinc-600">{t("total")}</dt><dd><Money amount={order.total} /></dd></div>
          <div className="flex justify-between"><dt className="text-zinc-600">{t("advance")}</dt><dd><Money amount={order.paid} /></dd></div>
          <div className="flex justify-between font-semibold"><dt>{t("balance")}</dt><dd><Money amount={order.balance} /></dd></div>
          <div className="flex justify-between">
            <dt className="text-zinc-600">{t("delivery")}</dt>
            <dd className="flex items-center gap-1.5">
              <CalendarDays className="size-4 text-zinc-500" />
              {format.dateTime(new Date(`${order.deliveryDate}T00:00:00`), { dateStyle: "medium" })}
            </dd>
          </div>
        </dl>
        <div className="space-y-2 p-4 pt-0">
          <p className="rounded-xl bg-brand-50 p-3 text-sm text-brand-900">{t("nextStep")}</p>
          <LinkButton href={`/factory-orders/new?so=${order.number}`} className="w-full">
            <Factory className="size-4" /> {t("createPo")}
          </LinkButton>
          <LinkButton href={`/orders/view?number=${order.number}`} variant="secondary" className="w-full">
            {t("viewOrder")}
          </LinkButton>
          <a
            href={`/api/sale-orders/${order.number}/invoice`}
            target="_blank"
            rel="noreferrer"
            className="flex min-h-11 w-full items-center justify-center gap-2 rounded-xl text-sm font-semibold text-brand-800 hover:bg-brand-50"
          >
            <FileText className="size-4" /> {t("viewInvoice")}
          </a>
          <LinkButton href="/catalog" variant="ghost" className="w-full">
            {t("createAnother")}
          </LinkButton>
        </div>
      </Card>
    </>
  );
}
