"use client";

import { ArrowLeft } from "lucide-react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useTranslations } from "next-intl";
import { useState } from "react";
import { isPastDate } from "@/components/DateInput";
import { Button, Card, LinkButton, LoadState, Money, PageHeader } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { DeliveryDto, SaleOrderDto } from "@/lib/api-types";
import { orderItemsSummary } from "@/lib/sale-orders";
import { DeliveryFields, type DeliveryValues } from "../DeliveryFields";

export function ScheduleDelivery() {
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const number = useSearchParams().get("so") ?? "";
  const { data: so, error, loading, reload } = useApiQuery<SaleOrderDto>(number ? `/api/sale-orders/${encodeURIComponent(number)}` : null);

  if (!so) {
    if (!number || (error && errorKey(error) === "notFound")) return <NotReady />;
    return <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />;
  }
  if (so.status !== "received") return <NotReady />;
  // Keyed on the Sale Order's version so a kept-alive page starts fresh once it changes.
  return <Form key={`${so.number}-${so.version}`} so={so} />;
}

function NotReady() {
  const t = useTranslations("deliveryForm");
  return (
    <Card className="p-6 text-center text-sm">
      <p className="mb-4 text-zinc-600">{t("notReady")}</p>
      <LinkButton href="/deliveries">{t("back")}</LinkButton>
    </Card>
  );
}

function Form({ so }: { so: SaleOrderDto }) {
  const t = useTranslations("deliveryForm");
  const td = useTranslations("deliveries");
  const te = useTranslations("errors");
  const router = useRouter();
  const [values, setValues] = useState<DeliveryValues>({ scheduledFor: "", address: so.customerAddress ?? "", note: "", workerIds: [] });
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<unknown>(null);
  const valid = values.scheduledFor !== "" && !isPastDate(values.scheduledFor) && values.address.trim() !== "";

  const save = async () => {
    setSaving(true);
    setProblem(null);
    try {
      const d = await api<DeliveryDto>("/api/deliveries", { method: "POST", json: { saleOrderNumber: so.number, ...values } });
      setSaving(false);
      router.push(`/deliveries/view?number=${d.number}`);
    } catch (e) {
      setProblem(e);
      setSaving(false);
    }
  };

  return (
    <>
      <Link href="/deliveries" className="mb-3 inline-flex min-h-10 items-center gap-1 text-sm font-medium text-brand-700">
        <ArrowLeft className="size-4 rtl:rotate-180" /> {t("back")}
      </Link>
      <PageHeader title={t("newTitle")} subtitle={t("newSubtitle", { number: so.number, customer: so.customerName })} />
      <Card className="max-w-2xl p-4">
        <p className="mb-4 text-sm text-zinc-600">
          {orderItemsSummary(so.lines)} · {td("collect")} <Money amount={so.balance} className="font-semibold" />
        </p>
        <DeliveryFields values={values} onChange={setValues} />
        {problem !== null && (
          <p role="alert" className="mt-4 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
            {te(errorKey(problem))}
          </p>
        )}
        <Button className="mt-5" disabled={!valid || saving} onClick={() => void save()}>
          {t("save")}
        </Button>
      </Card>
    </>
  );
}
