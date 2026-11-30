"use client";

import { ArrowLeft, Ban, Camera, CheckCircle2, Pencil } from "lucide-react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { isPastDate } from "@/components/DateInput";
import { ReasonForm, SaveForm } from "@/components/InlineForm";
import { PaymentMethodPicker } from "@/components/PaymentMethodPicker";
import { DeliveryStatusBadge } from "@/components/StatusBadge";
import { Badge, Button, Card, LinkButton, LoadState, Money, PageHeader } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { DeliveryDto, PaymentMethod } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { uploadDocumentPhoto } from "@/lib/photos";
import { DeliveryFields, type DeliveryValues } from "../DeliveryFields";

type Panel = "change" | "cancel" | "delivered" | null;

export function DeliveryDetail() {
  const t = useTranslations("deliveryDetail");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const number = useSearchParams().get("number") ?? "";
  const { data: d, error, loading, reload } = useApiQuery<DeliveryDto>(number ? `/api/deliveries/${encodeURIComponent(number)}` : null);

  if (!d) {
    if (!number || (error && errorKey(error) === "notFound")) {
      return (
        <Card className="p-6 text-center">
          <p className="mb-4 text-sm text-zinc-600">{t("notFound", { number })}</p>
          <LinkButton href="/deliveries">{t("back")}</LinkButton>
        </Card>
      );
    }
    return <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />;
  }
  return <Detail key={d.version} d={d} reload={reload} />;
}

function Detail({ d, reload }: { d: DeliveryDto; reload: () => void }) {
  const t = useTranslations("deliveryDetail");
  const format = useFormatter();
  const [panel, setPanel] = useState<Panel>(null);
  const date = (s: string) => format.dateTime(new Date(`${s}T00:00:00`), { dateStyle: "medium" });
  const done = () => {
    setPanel(null);
    reload();
  };
  const scheduled = d.status === "scheduled";

  return (
    <>
      <Link href="/deliveries" className="mb-3 inline-flex min-h-10 items-center gap-1 text-sm font-medium text-brand-700">
        <ArrowLeft className="size-4 rtl:rotate-180" /> {t("back")}
      </Link>
      <PageHeader
        title={t("title", { number: d.number })}
        subtitle={t("subtitle", { saleOrder: d.saleOrderNumber, customer: d.customerName, phone: d.customerPhone })}
        actions={
          scheduled && (
            <span className="flex flex-wrap gap-2">
              <Button onClick={() => setPanel("delivered")}>
                <CheckCircle2 className="size-4" /> {t("markDelivered")}
              </Button>
              <Button variant="secondary" onClick={() => setPanel("change")}>
                <Pencil className="size-4" /> {t("change")}
              </Button>
              <Button variant="ghost" className="text-red-700" onClick={() => setPanel("cancel")}>
                <Ban className="size-4" /> {t("cancel")}
              </Button>
            </span>
          )
        }
      />

      {d.status === "delivered" && (
        <div role="status" className="mb-4 rounded-xl bg-brand-50 px-3 py-2 text-sm text-brand-900">
          <p className="font-semibold">
            {t("delivered", { date: format.dateTime(new Date(d.deliveredAt!), { dateStyle: "medium", timeStyle: "short" }), name: d.receivedBy ?? "" })}
          </p>
          {d.owingReason && <p>{t("owing", { reason: d.owingReason })}</p>}
          {d.proofPhotoUrl && (
            <a href={d.proofPhotoUrl} target="_blank" rel="noreferrer" className="font-medium underline">
              {t("viewProof")}
            </a>
          )}
        </div>
      )}
      {d.status === "cancelled" && (
        <p role="status" className="mb-4 rounded-xl bg-zinc-100 px-3 py-2 text-sm text-zinc-700">{t("cancelled", { reason: d.cancelReason ?? "" })}</p>
      )}

      {panel === "change" && <ChangeForm d={d} onCancel={() => setPanel(null)} onDone={done} />}
      {panel === "cancel" && (
        <ReasonForm
          title={t("cancelTitle")}
          hint={t("cancelHint")}
          confirm={t("cancel")}
          onCancel={() => setPanel(null)}
          onSave={(reason) => api(`/api/deliveries/${d.number}/cancel`, { method: "POST", json: { reason, version: d.version } }).then(done)}
        />
      )}
      {panel === "delivered" && <DeliveredForm d={d} onCancel={() => setPanel(null)} onDone={done} />}

      <div className="mb-5 grid grid-cols-2 gap-3 lg:grid-cols-4">
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{t("status")}</div>
          <div className="mt-1"><DeliveryStatusBadge status={d.status} /></div>
        </Card>
        <Card className="p-4">
          <div className="text-sm text-zinc-600">{t("date")}</div>
          <div className="font-semibold">{date(d.scheduledFor)}</div>
        </Card>
        <Card className="col-span-2 p-4">
          <div className="text-sm text-zinc-600">{t("collect")}</div>
          <Money amount={d.balanceToCollect} className="text-lg font-semibold" />
        </Card>
      </div>

      <Card className="p-4">
        <dl className="space-y-3 text-sm">
          <div><dt className="text-zinc-600">{t("items")}</dt><dd className="font-medium">{d.items}</dd></div>
          <div><dt className="text-zinc-600">{t("address")}</dt><dd>{d.address}</dd></div>
          <div>
            <dt className="text-zinc-600">{t("team")}</dt>
            <dd>
              {d.team.length === 0 ? (
                <Badge tone="amber">{t("noTeam")}</Badge>
              ) : (
                <ul>
                  {d.team.map((w) => (
                    <li key={w.id}>
                      {w.name} <span className="text-zinc-500">· {w.role} · {w.phone}</span>
                    </li>
                  ))}
                </ul>
              )}
            </dd>
          </div>
          {d.note && <div><dt className="text-zinc-600">{t("note")}</dt><dd>{d.note}</dd></div>}
        </dl>
      </Card>
    </>
  );
}

function ChangeForm({ d, onDone, onCancel }: { d: DeliveryDto; onDone: () => void; onCancel: () => void }) {
  const t = useTranslations("deliveryDetail");
  const [values, setValues] = useState<DeliveryValues>({
    scheduledFor: d.scheduledFor,
    address: d.address,
    note: d.note ?? "",
    workerIds: d.team.map((w) => w.id),
  });
  return (
    <SaveForm
      title={t("changeTitle")}
      canSave={values.scheduledFor !== "" && !isPastDate(values.scheduledFor, d.scheduledFor) && values.address.trim() !== ""}
      saveText={t("save")}
      onCancel={onCancel}
      onSave={() => api(`/api/deliveries/${d.number}`, { method: "PUT", json: { ...values, version: d.version } }).then(onDone)}
    >
      <DeliveryFields values={values} onChange={setValues} keep={d.scheduledFor} />
    </SaveForm>
  );
}

/** Who received it, a proof photo, money collected now, and a reason if money is still owed. */
function DeliveredForm({ d, onDone, onCancel }: { d: DeliveryDto; onDone: () => void; onCancel: () => void }) {
  const t = useTranslations("deliveryDetail");
  const format = useFormatter();
  const [receivedBy, setReceivedBy] = useState("");
  const [photo, setPhoto] = useState<File | null>(null);
  const [amountText, setAmountText] = useState("");
  const [method, setMethod] = useState<PaymentMethod>("cash");
  const [owingReason, setOwingReason] = useState("");
  const amount = amountText.trim() === "" ? 0 : parseAmount(amountText);
  const owing = d.balanceToCollect - (amount ?? 0);
  const valid = receivedBy.trim() !== "" && amount !== null && amount <= d.balanceToCollect && (owing <= 0 || owingReason.trim() !== "");

  const save = async () => {
    const proof = photo ? await uploadDocumentPhoto(photo) : null;
    await api(`/api/deliveries/${d.number}/delivered`, {
      method: "POST",
      json: {
        receivedBy,
        proofPhotoId: proof?.id ?? null,
        payment: amount ? { method, amount } : null,
        owingReason: owing > 0 ? owingReason : null,
        version: d.version,
      },
    });
    onDone();
  };

  return (
    <SaveForm
      title={t("deliveredTitle")}
      canSave={valid}
      saveText={t("save")}
      onCancel={onCancel}
      onSave={save}
      messages={{ moreThanBalance: t("moreThanBalance") }}
    >
      <label className="mb-3 block text-sm">
        <span className="mb-1 block font-semibold">{t("receivedBy")} *</span>
        <input value={receivedBy} onChange={(e) => setReceivedBy(e.target.value)} className="min-h-11 w-full rounded-xl border border-black/10 px-3" />
      </label>
      <label className="mb-3 block text-sm">
        <span className="mb-1 block font-semibold">{t("proof")}</span>
        <span className="flex min-h-11 cursor-pointer items-center gap-2 rounded-xl border border-dashed border-black/20 px-3 text-brand-800">
          <Camera className="size-4" /> {photo ? t("photoAdded") : t("addPhoto")}
          <input type="file" accept="image/*" capture="environment" className="sr-only" onChange={(e) => setPhoto(e.target.files?.[0] ?? null)} />
        </span>
      </label>
      {d.balanceToCollect > 0 && (
        <>
          <label className="block text-sm">
            <span className="mb-1 block font-semibold">{t("collected")}</span>
            <input
              inputMode="numeric"
              value={amountText}
              onChange={(e) => setAmountText(e.target.value)}
              className="min-h-11 w-full rounded-xl border border-black/10 px-3 font-semibold tabular-nums"
            />
            <span className="mt-1 block text-xs text-zinc-500">{t("collectedHint", { amount: format.number(d.balanceToCollect) })}</span>
          </label>
          {amount !== null && amount > d.balanceToCollect && <p className="mt-1 text-xs text-red-700">{t("moreThanBalance")}</p>}
          {amount !== null && amount > 0 && <PaymentMethodPicker value={method} onChange={setMethod} />}
          {owing > 0 && amount !== null && (
            <label className="mt-4 block text-sm">
              <span className="mb-1 block font-semibold">{t("owingReason")} *</span>
              <input value={owingReason} onChange={(e) => setOwingReason(e.target.value)} className="min-h-11 w-full rounded-xl border border-black/10 px-3" />
              <span className="mt-1 block text-xs text-amber-800">{t("owingHint", { amount: format.number(owing) })}</span>
            </label>
          )}
        </>
      )}
    </SaveForm>
  );
}
