"use client";

import { ArrowLeftRight, Lock, Unlock } from "lucide-react";
import { useFormatter, useTranslations } from "next-intl";
import { useState } from "react";
import { ReasonForm, SaveForm } from "@/components/InlineForm";
import { ResponsiveTable } from "@/components/ResponsiveTable";
import { Button, Card, LoadState, Money, PageHeader } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { CashBookDto, MoneyAccountKey } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { useCan, useMoney } from "@/lib/session";

const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";
const accountKeys: MoneyAccountKey[] = ["cash", "bank", "card"];

type Panel = "move" | "close" | "reopen" | null;

/** One day's money in and out of cash, bank and card, with the end-of-day cash count. */
export default function CashBookPage() {
  const t = useTranslations("cashBook");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const format = useFormatter();
  const money = useMoney();
  const allowed = useCan("operations.manage");
  const canReopen = useCan("finance.corrections");
  const [date, setDate] = useState("");
  const [panel, setPanel] = useState<Panel>(null);
  const { data, error, loading, reload } = useApiQuery<CashBookDto>(allowed ? `/api/finance/cash-book${date ? `?date=${date}` : ""}` : null);

  if (!allowed) return <Card className="p-6 text-center text-sm text-zinc-600">{te("notAllowed")}</Card>;
  const done = () => {
    setPanel(null);
    reload();
  };

  return (
    <>
      <PageHeader
        title={t("title")}
        subtitle={t("subtitle")}
        actions={
          data?.isToday &&
          !data.closing && (
            <span className="flex flex-wrap gap-2">
              <Button variant="secondary" onClick={() => setPanel("move")}>
                <ArrowLeftRight className="size-4" /> {t("moveMoney")}
              </Button>
              <Button onClick={() => setPanel("close")}>
                <Lock className="size-4" /> {t("closeDay")}
              </Button>
            </span>
          )
        }
      />

      <label className="mb-4 block max-w-xs text-sm">
        <span className="mb-1 block font-medium">{t("date")}</span>
        <input type="date" className={inputClass} value={date || data?.date || ""} onChange={(e) => setDate(e.target.value)} />
      </label>

      {data === undefined ? (
        <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />
      ) : (
        <>
          {panel === "move" && <MoveMoney onCancel={() => setPanel(null)} onDone={done} />}
          {panel === "close" && <CloseDay book={data.accounts.find((a) => a.key === "cash")?.closing ?? 0} onCancel={() => setPanel(null)} onDone={done} />}
          {panel === "reopen" && data.closing && (
            <ReasonForm
              title={t("reopenTitle")}
              hint={t("reopenHint")}
              confirm={t("reopen")}
              onCancel={() => setPanel(null)}
              onSave={(reason) => api(`/api/finance/day-close/${data.closing!.id}/reopen`, { method: "POST", json: { reason } }).then(done)}
            />
          )}

          {data.closing && (
            <div role="status" className="mb-4 flex flex-wrap items-center justify-between gap-2 rounded-xl bg-brand-50 px-3 py-2 text-sm text-brand-900">
              <div>
                <p className="font-semibold">
                  {t("closed", { name: data.closing.closedBy, counted: money(data.closing.countedCash), book: money(data.closing.bookCash) })}
                </p>
                {data.closing.difference !== 0 && <p>{t("closedDifference", { amount: money(data.closing.difference), reason: data.closing.reason ?? "" })}</p>}
              </div>
              {canReopen && (
                <Button variant="secondary" onClick={() => setPanel("reopen")}>
                  <Unlock className="size-4" /> {t("reopen")}
                </Button>
              )}
            </div>
          )}

          <div className="mb-5 grid grid-cols-[minmax(0,1fr)] gap-3 sm:grid-cols-3">
            {data.accounts.map((a) => (
              <Card key={a.key} className="p-4" data-testid={`account-${a.key}`}>
                <h2 className="mb-2 font-semibold text-brand-900">{t(`accounts.${a.key}`)}</h2>
                <dl className="space-y-1 text-sm">
                  <div className="flex justify-between"><dt className="text-zinc-600">{t("opening")}</dt><dd><Money amount={a.opening} /></dd></div>
                  <div className="flex justify-between text-brand-800"><dt>{t("in")}</dt><dd>+ <Money amount={a.in} /></dd></div>
                  <div className="flex justify-between text-red-700"><dt>{t("out")}</dt><dd>− <Money amount={a.out} /></dd></div>
                  <div className="flex justify-between border-t border-black/5 pt-1 font-semibold" data-testid={`closing-${a.key}`}>
                    <dt>{t("closing")}</dt>
                    <dd><Money amount={a.closing} /></dd>
                  </div>
                </dl>
              </Card>
            ))}
          </div>

          <h2 className="mb-3 font-semibold text-brand-900">{t("movements")}</h2>
          <ResponsiveTable
            rows={data.movements}
            rowKey={(m) => `${m.entryNumber}-${m.account}`}
            empty={t("none")}
            columns={[
              { key: "time", label: t("time"), render: (m) => format.dateTime(new Date(m.at), { timeStyle: "short" }) },
              { key: "description", label: t("description"), primary: true, render: (m) => <span className="font-medium">{m.description}</span> },
              { key: "account", label: t("account"), render: (m) => t(`accounts.${m.account}`) },
              { key: "in", label: t("in"), align: "end", render: (m) => (m.in ? <Money amount={m.in} className="text-brand-800" /> : "") },
              { key: "out", label: t("out"), align: "end", render: (m) => (m.out ? <Money amount={m.out} className="text-red-700" /> : "") },
              { key: "entry", label: t("entry"), render: (m) => <span className="text-zinc-500">{m.entryNumber}</span> },
            ]}
          />
        </>
      )}
    </>
  );
}

function MoveMoney({ onDone, onCancel }: { onDone: () => void; onCancel: () => void }) {
  const t = useTranslations("cashBook");
  const [from, setFrom] = useState<MoneyAccountKey>("cash");
  const [to, setTo] = useState<MoneyAccountKey>("bank");
  const [amountText, setAmountText] = useState("");
  const [note, setNote] = useState("");
  const amount = parseAmount(amountText);
  const select = (value: MoneyAccountKey, onChange: (k: MoneyAccountKey) => void, label: string) => (
    <label className="text-sm">
      <span className="mb-1 block font-semibold">{label}</span>
      <select className={inputClass} value={value} onChange={(e) => onChange(e.target.value as MoneyAccountKey)}>
        {accountKeys.map((k) => (
          <option key={k} value={k}>{t(`accounts.${k}`)}</option>
        ))}
      </select>
    </label>
  );
  return (
    <SaveForm
      title={t("moveTitle")}
      hint={t("moveHint")}
      canSave={from !== to && amount !== null && amount > 0}
      saveText={t("save")}
      onCancel={onCancel}
      onSave={() => api("/api/finance/transfers", { method: "POST", json: { from, to, amount, note } }).then(onDone)}
    >
      <div className="mb-3 grid grid-cols-2 gap-3">
        {select(from, setFrom, t("fromAccount"))}
        {select(to, setTo, t("toAccount"))}
      </div>
      <label className="mb-3 block text-sm">
        <span className="mb-1 block font-semibold">{t("amount")} *</span>
        <input inputMode="numeric" className={`${inputClass} font-semibold tabular-nums`} value={amountText} onChange={(e) => setAmountText(e.target.value)} />
      </label>
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{t("note")}</span>
        <input className={inputClass} value={note} onChange={(e) => setNote(e.target.value)} />
      </label>
    </SaveForm>
  );
}

function CloseDay({ book, onDone, onCancel }: { book: number; onDone: () => void; onCancel: () => void }) {
  const t = useTranslations("cashBook");
  const money = useMoney();
  const [countedText, setCountedText] = useState("");
  const [reason, setReason] = useState("");
  const counted = countedText.trim() === "" ? null : parseAmount(countedText);
  const difference = counted === null ? 0 : counted - book;
  return (
    <SaveForm
      title={t("closeTitle")}
      hint={t("closeHint")}
      canSave={counted !== null && (difference === 0 || reason.trim() !== "")}
      saveText={t("closeDay")}
      onCancel={onCancel}
      onSave={() => api("/api/finance/day-close", { method: "POST", json: { countedCash: counted, reason } }).then(onDone)}
    >
      <dl className="mb-3 flex justify-between text-sm">
        <dt className="text-zinc-600">{t("bookCash")}</dt>
        <dd><Money amount={book} className="font-semibold" /></dd>
      </dl>
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{t("counted")} *</span>
        <input inputMode="numeric" className={`${inputClass} font-semibold tabular-nums`} value={countedText} onChange={(e) => setCountedText(e.target.value)} />
      </label>
      {counted !== null && difference !== 0 && (
        <>
          <p className={`mt-2 text-sm font-semibold ${difference < 0 ? "text-red-700" : "text-amber-800"}`}>
            {difference < 0 ? t("short", { amount: money(-difference) }) : t("over", { amount: money(difference) })}
          </p>
          <label className="mt-3 block text-sm">
            <span className="mb-1 block font-semibold">{t("reason")} *</span>
            <input className={inputClass} value={reason} onChange={(e) => setReason(e.target.value)} />
          </label>
        </>
      )}
    </SaveForm>
  );
}
