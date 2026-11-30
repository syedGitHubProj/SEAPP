"use client";

import { ArrowLeft } from "lucide-react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { badInputClass as badClass, FutureDateInput, isPastDate } from "@/components/DateInput";
import { Button, Card, Money, PageHeader } from "@/components/ui";
import { api, ApiError, errorKey, useApiQuery } from "@/lib/api";
import type { FactoryDto, PurchaseOrderDto, SaleOrderDto, SaleOrderSummaryDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { isAfterPromised } from "@/lib/dates";
import { useCan } from "@/lib/session";

const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";

/** Sale Orders that can still get factory orders. */
const open = (o: { status: string }) => !["cancelled", "delivered", "closed"].includes(o.status);

export function NewPurchaseOrder() {
  const t = useTranslations("newPo");
  const te = useTranslations("errors");
  const router = useRouter();
  const format = useFormatter();
  const params = useSearchParams();
  // A Manager enters the factory cost now; a Salesman's factory order goes to a Manager for the cost.
  const manages = useCan("operations.manage");
  const seesCosts = useCan("catalog.prices");
  const entersCost = manages && seesCosts;
  const factories = useApiQuery<FactoryDto[]>("/api/factories").data ?? [];
  // The API sends a Salesman only their own Sale Orders.
  const candidates = (useApiQuery<SaleOrderSummaryDto[]>("/api/sale-orders?take=300").data ?? []).filter(open);

  const [soNumber, setSoNumber] = useState(params.get("so") ?? "");
  const so = useApiQuery<SaleOrderDto>(soNumber ? `/api/sale-orders/${encodeURIComponent(soNumber)}` : null).data;
  const [factoryId, setFactoryId] = useState("");
  const [expected, setExpected] = useState("");
  const [note, setNote] = useState("");
  const [selected, setSelected] = useState<Record<string, boolean>>({});
  const [costs, setCosts] = useState<Record<string, string>>({});
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<unknown>(null);

  const current = so && so.number === soNumber.toUpperCase() && open(so) ? so : undefined;
  const openLines = current ? current.lines.filter((l) => l.purchaseOrderNumber === null) : [];
  const isSelected = (id: string) => selected[id] ?? true; // all open lines ticked by default
  const costOf = (id: string) => parseAmount(costs[id] ?? "") ?? 0;
  const chosen = openLines.filter((l) => isSelected(l.id));
  const totalCost = chosen.reduce((s, l) => s + costOf(l.id) * l.quantity, 0);
  // The expected date can't be before today (Pakistan time); shown in red straight away.
  const pastDate = isPastDate(expected);
  const valid = current && factoryId && expected && !pastDate && chosen.length > 0 && (!entersCost || chosen.every((l) => costOf(l.id) > 0));

  // The server's message for a field, if it found a problem with it.
  const serverFields = problem instanceof ApiError ? problem.fields : {};
  const messageOf = (code: string | undefined) => (code ? (te.has(code) ? te(code) : te("checkFields")) : null);
  const factoryError = messageOf(serverFields.factoryId?.[0]);
  const dateError = messageOf(serverFields.expectedDate?.[0]);
  // Allowed, but the Manager is told the customer was promised an earlier date.
  const lateWarning =
    current && isAfterPromised(expected, current.deliveryDate)
      ? t("afterPromised", { date: format.dateTime(new Date(`${current.deliveryDate}T00:00:00`), { dateStyle: "medium" }) })
      : null;
  const lineError = (id: string) => {
    const i = chosen.findIndex((l) => l.id === id);
    const code = i < 0 ? undefined : serverFields[`lines[${i}]`]?.[0];
    return code === "alreadyOrdered" ? null : messageOf(code); // "already ordered" has its own message below
  };

  const create = async () => {
    if (!current) return;
    setSaving(true);
    setProblem(null);
    try {
      const po = await api<PurchaseOrderDto>("/api/purchase-orders", {
        method: "POST",
        json: {
          saleOrderNumber: current.number,
          factoryId,
          expectedDate: expected,
          note,
          lines: chosen.map((l) => ({ saleOrderLineId: l.id, unitCost: entersCost ? costOf(l.id) : null })),
        },
      });
      // Next.js keeps this page alive; clear it for the next factory order.
      setSaving(false);
      setSelected({});
      setCosts({});
      setNote("");
      router.push(`/factory-orders/view?number=${po.number}`);
    } catch (e) {
      setProblem(e);
      setSaving(false);
    }
  };
  const taken = problem instanceof ApiError && Object.values(problem.fields).flat().includes("alreadyOrdered");

  return (
    <>
      <Link href="/factory-orders" className="mb-3 inline-flex min-h-10 items-center gap-1 text-sm font-medium text-brand-700">
        <ArrowLeft className="size-4 rtl:rotate-180" /> {t("back")}
      </Link>
      <PageHeader title={t("title")} subtitle={t("subtitle")} />

      <div className="grid grid-cols-[minmax(0,1fr)] gap-5 lg:grid-cols-[minmax(0,1fr)_22rem]">
        <div className="space-y-5">
          <Card className="p-4">
            <label className="block text-sm">
              <span className="mb-1 block font-semibold">{t("salesOrder")} *</span>
              <select
                className={inputClass}
                value={candidates.some((o) => o.number === soNumber) ? soNumber : ""}
                onChange={(e) => {
                  setSoNumber(e.target.value);
                  setSelected({});
                  setCosts({});
                }}
              >
                <option value="">{t("chooseSalesOrder")}</option>
                {candidates.map((o) => (
                  <option key={o.number} value={o.number}>
                    {o.number} — {o.customerName}
                  </option>
                ))}
              </select>
            </label>
            {current && openLines.length === 0 && <p className="mt-2 text-sm text-zinc-500">{t("alreadyOrdered", { number: current.number })}</p>}
          </Card>

          {openLines.length > 0 && (
            <Card className="p-4">
              <h2 className="mb-1 font-semibold text-brand-900">{t("linesTitle")}</h2>
              <p className="mb-3 text-xs text-zinc-500">{t("linesHint")}</p>
              <ul className="divide-y divide-black/5">
                {openLines.map((l) => {
                  const label = [l.designName, l.itemName].filter(Boolean).join(" — ");
                  return (
                    <li key={l.id} className="flex flex-wrap items-center gap-3 py-3">
                      <label className="flex min-w-0 flex-1 items-center gap-3">
                        <input
                          type="checkbox"
                          checked={isSelected(l.id)}
                          onChange={(e) => setSelected((s) => ({ ...s, [l.id]: e.target.checked }))}
                          className="size-5 shrink-0 accent-brand-700"
                        />
                        <span className="min-w-0">
                          <span className="block font-medium">{label}</span>
                          <span className="block text-xs text-zinc-500">
                            {[l.materialName, l.colorName].filter(Boolean).join(" · ")} {t("qtyAndSale", { qty: l.quantity })} <Money amount={l.total} />
                          </span>
                        </span>
                      </label>
                      {entersCost && (
                        <label className="w-full text-sm sm:w-44">
                          <span className="mb-1 block text-xs font-medium text-zinc-600">{t("unitCost")}</span>
                          <input
                            inputMode="numeric"
                            aria-label={t("unitCostFor", { item: l.itemName })}
                            disabled={!isSelected(l.id)}
                            value={costs[l.id] ?? ""}
                            onChange={(e) => {
                              setCosts((c) => ({ ...c, [l.id]: e.target.value }));
                              setProblem(null);
                            }}
                            aria-invalid={lineError(l.id) ? true : undefined}
                            className={`${lineError(l.id) ? badClass : inputClass} tabular-nums disabled:bg-zinc-100`}
                          />
                          {lineError(l.id) && <span className="mt-1 block text-xs font-medium text-red-700">{lineError(l.id)}</span>}
                        </label>
                      )}
                    </li>
                  );
                })}
              </ul>
            </Card>
          )}
        </div>

        <Card className="h-fit p-4 lg:sticky lg:top-20">
          <label className="mb-4 block text-sm">
            <span className="mb-1 block font-semibold">{t("factory")} *</span>
            <select
              className={factoryError ? badClass : inputClass}
              aria-invalid={factoryError ? true : undefined}
              value={factoryId}
              onChange={(e) => {
                setFactoryId(e.target.value);
                setProblem(null);
              }}
            >
              <option value="">{t("chooseFactory")}</option>
              {factories.map((f) => (
                <option key={f.id} value={f.id}>{f.name} — {f.city}</option>
              ))}
            </select>
            {factoryError && <span className="mt-1 block text-xs font-medium text-red-700">{factoryError}</span>}
          </label>
          <label className="mb-4 block text-sm">
            <span className="mb-1 block font-semibold">{t("expected")} *</span>
            <FutureDateInput
              value={expected}
              error={dateError}
              warning={lateWarning}
              onChange={(value) => {
                setExpected(value);
                setProblem(null);
              }}
            />
          </label>
          <label className="mb-4 block text-sm">
            <span className="mb-1 block font-semibold">{t("note")}</span>
            <input className={inputClass} value={note} onChange={(e) => setNote(e.target.value)} />
          </label>
          {entersCost ? (
            <dl className="space-y-1.5 border-t border-black/5 pt-3 text-sm">
              <div className="flex justify-between font-semibold"><dt>{t("totalCost")}</dt><dd><Money amount={totalCost} /></dd></div>
              {totalCost > 0 && (
                <div className="flex justify-between text-zinc-600">
                  <dt>{t("marginOnLines")}</dt>
                  <dd><Money amount={chosen.reduce((s, l) => s + l.total, 0) - totalCost} /></dd>
                </div>
              )}
            </dl>
          ) : (
            <p className="rounded-xl bg-amber-50 p-3 text-xs text-amber-900">{t("needsApproval")}</p>
          )}
          {!valid && <p className="mt-3 text-xs text-zinc-500">{t(entersCost ? "fillRequiredCosts" : "fillRequired")}</p>}
          {problem !== null && (
            <p role="alert" className="mt-3 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
              {taken ? t("itemsTaken") : te(errorKey(problem))}
            </p>
          )}
          <Button className="mt-4 w-full" disabled={!valid || saving} onClick={() => void create()}>
            {entersCost ? t("create") : t("send")}
          </Button>
        </Card>
      </div>
    </>
  );
}
