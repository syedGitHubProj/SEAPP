"use client";

import { ArrowLeft, Camera, Check } from "lucide-react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useTranslations } from "next-intl";
import { useState } from "react";
import { Button, Card, LinkButton, LoadState, PageHeader } from "@/components/ui";
import { api, ApiError, errorKey, useApiQuery } from "@/lib/api";
import type { PurchaseOrderDto } from "@/lib/api-types";
import { uploadDocumentPhoto } from "@/lib/photos";

const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";
const awaitingGoods = ["ordered", "inProduction", "partlyReceived"];

type LineState = { arrived: boolean; condition: "good" | "damaged"; note: string };

export function NewReceipt() {
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const number = useSearchParams().get("po") ?? "";
  const { data: po, error, loading, reload } = useApiQuery<PurchaseOrderDto>(number ? `/api/purchase-orders/${encodeURIComponent(number)}` : null);

  if (!po) {
    if (!number || (error && errorKey(error) === "notFound")) return <NotWaiting />;
    return <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />;
  }
  if (!awaitingGoods.includes(po.status)) return <NotWaiting />;
  // Next.js keeps a visited page alive; keying on the factory order's version starts a fresh form
  // once goods have been received on it.
  return <ReceiptForm key={`${po.number}-${po.version}`} po={po} />;
}

function NotWaiting() {
  const t = useTranslations("newReceipt");
  return (
    <Card className="p-6 text-center text-sm">
      <p className="mb-4 text-zinc-600">{t("notFound")}</p>
      <LinkButton href="/receiving">{t("back")}</LinkButton>
    </Card>
  );
}

function ReceiptForm({ po }: { po: PurchaseOrderDto }) {
  const t = useTranslations("newReceipt");
  const tr = useTranslations("receiving");
  const te = useTranslations("errors");
  const router = useRouter();
  const waiting = po.lines.filter((l) => l.receiptNumber === null);
  const [lines, setLines] = useState<Record<string, LineState>>(() =>
    Object.fromEntries(waiting.map((l) => [l.id, { arrived: true, condition: "good" as const, note: "" }])),
  );
  const [invoiceNo, setInvoiceNo] = useState("");
  const [note, setNote] = useState("");
  const [photo, setPhoto] = useState<File | null>(null);
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<unknown>(null);

  const chosen = waiting.filter((l) => lines[l.id].arrived);
  const valid = chosen.length > 0 && chosen.every((l) => lines[l.id].condition === "good" || lines[l.id].note.trim() !== "");
  const set = (id: string, patch: Partial<LineState>) => setLines((s) => ({ ...s, [id]: { ...s[id], ...patch } }));

  const save = async () => {
    setSaving(true);
    setProblem(null);
    try {
      const invoicePhotoId = photo ? (await uploadDocumentPhoto(photo)).id : null;
      await api("/api/goods-receipts", {
        method: "POST",
        json: {
          purchaseOrderNumber: po.number,
          factoryInvoiceNo: invoiceNo,
          note,
          invoicePhotoId,
          lines: chosen.map((l) => ({ purchaseOrderLineId: l.id, condition: lines[l.id].condition, note: lines[l.id].note })),
        },
      });
      setSaving(false);
      router.push("/receiving");
    } catch (e) {
      setProblem(e);
      setSaving(false);
    }
  };
  const photoCode = problem instanceof ApiError ? problem.fields.file?.[0] : undefined;

  return (
    <>
      <Link href="/receiving" className="mb-3 inline-flex min-h-10 items-center gap-1 text-sm font-medium text-brand-700">
        <ArrowLeft className="size-4 rtl:rotate-180" /> {t("back")}
      </Link>
      <PageHeader title={t("title")} subtitle={t("subtitle", { number: po.number, factory: po.factoryName, saleOrder: po.saleOrderNumber })} />

      <div className="grid grid-cols-[minmax(0,1fr)] gap-5 lg:grid-cols-[minmax(0,1fr)_22rem]">
        <Card className="p-4">
          <h2 className="font-semibold text-brand-900">{t("itemsTitle")}</h2>
          <p className="mb-3 text-xs text-zinc-500">{t("itemsHint")}</p>
          <ul className="divide-y divide-black/5">
            {po.lines.map((l) => {
              const s = lines[l.id];
              return (
                <li key={l.id} className="space-y-2 py-3">
                  {s === undefined ? (
                    <p className="flex items-center gap-2 text-sm text-zinc-500">
                      <Check className="size-4 text-brand-700" /> {l.itemName} × {l.quantity} — {t("alreadyIn", { receipt: l.receiptNumber ?? "" })}
                    </p>
                  ) : (
                    <>
                      <label className="flex min-h-10 items-center gap-3 text-sm">
                        <input
                          type="checkbox"
                          aria-label={t("arrived", { item: l.itemName })}
                          checked={s.arrived}
                          onChange={(e) => set(l.id, { arrived: e.target.checked })}
                          className="size-5 accent-brand-700"
                        />
                        <span className="min-w-0">
                          <span className="block font-medium">{l.itemName} × {l.quantity}</span>
                          <span className="block text-xs text-zinc-500">{[l.designName, l.materialName, l.colorName].filter(Boolean).join(" · ")}</span>
                        </span>
                      </label>
                      {s.arrived && (
                        <div className="flex flex-wrap gap-2 ps-8">
                          <select
                            aria-label={t("conditionOf", { item: l.itemName })}
                            value={s.condition}
                            onChange={(e) => set(l.id, { condition: e.target.value as LineState["condition"] })}
                            className="min-h-10 rounded-xl border border-black/10 bg-white px-3 text-sm"
                          >
                            <option value="good">{tr("conditions.good")}</option>
                            <option value="damaged">{tr("conditions.damaged")}</option>
                          </select>
                          <input
                            aria-label={t("noteOf", { item: l.itemName })}
                            placeholder={s.condition === "damaged" ? t("damageNoteHint") : ""}
                            value={s.note}
                            onChange={(e) => set(l.id, { note: e.target.value })}
                            className="min-h-10 min-w-0 flex-1 rounded-xl border border-black/10 px-3 text-sm"
                          />
                        </div>
                      )}
                    </>
                  )}
                </li>
              );
            })}
          </ul>
        </Card>

        <Card className="h-fit p-4 lg:sticky lg:top-20">
          <label className="mb-4 block text-sm">
            <span className="mb-1 block font-semibold">{t("invoiceNo")}</span>
            <input className={inputClass} value={invoiceNo} onChange={(e) => setInvoiceNo(e.target.value)} />
          </label>
          <label className="mb-4 block text-sm">
            <span className="mb-1 block font-semibold">{t("photo")}</span>
            <span className="flex min-h-11 cursor-pointer items-center gap-2 rounded-xl border border-dashed border-black/20 px-3 text-brand-800">
              <Camera className="size-4" /> {photo ? t("photoAdded") : t("addPhoto")}
              <input type="file" accept="image/*" capture="environment" className="sr-only" onChange={(e) => setPhoto(e.target.files?.[0] ?? null)} />
            </span>
          </label>
          <label className="mb-4 block text-sm">
            <span className="mb-1 block font-semibold">{t("note")}</span>
            <input className={inputClass} value={note} onChange={(e) => setNote(e.target.value)} />
          </label>
          {!valid && <p className="mb-3 text-xs text-zinc-500">{t("fillRequired")}</p>}
          {problem !== null && (
            <p role="alert" className="mb-3 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
              {photoCode && te.has(photoCode) ? te(photoCode) : te(errorKey(problem))}
            </p>
          )}
          <Button className="w-full" disabled={!valid || saving} onClick={() => void save()}>
            {saving ? t("saving") : t("save")}
          </Button>
        </Card>
      </div>
    </>
  );
}
