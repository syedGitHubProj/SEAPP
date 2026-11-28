"use client";

import { useTranslations } from "next-intl";
import { useState, type ReactNode } from "react";
import { Button, Card } from "@/components/ui";
import { ApiError, errorKey } from "@/lib/api";

/** An inline form that only asks for a reason (cancel, reverse). */
export function ReasonForm({ title, hint, confirm, onSave, onCancel }: { title: string; hint: string; confirm: string; onSave: (reason: string) => Promise<unknown>; onCancel: () => void }) {
  const t = useTranslations("inlineForm");
  const [reason, setReason] = useState("");
  return (
    <SaveForm title={title} hint={hint} canSave={reason.trim() !== ""} onCancel={onCancel} onSave={() => onSave(reason)} saveText={confirm}>
      <label className="block text-sm">
        <span className="mb-1 block font-semibold">{t("reasonLabel")} *</span>
        <input value={reason} onChange={(e) => setReason(e.target.value)} className="min-h-11 w-full rounded-xl border border-black/10 px-3" />
      </label>
    </SaveForm>
  );
}

export function SaveForm({
  title,
  hint,
  canSave,
  saveText,
  onSave,
  onCancel,
  children,
  messages,
}: {
  title: string;
  hint?: string;
  canSave: boolean;
  saveText: string;
  /** Wording for field error codes the API may send back, e.g. { moreThanBalance: "That's more than the balance." }. */
  messages?: Record<string, string>;
  onSave: () => Promise<unknown>;
  onCancel: () => void;
  children: ReactNode;
}) {
  const t = useTranslations("inlineForm");
  const te = useTranslations("errors");
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<unknown>(null);
  const save = async () => {
    setSaving(true);
    setProblem(null);
    try {
      await onSave();
    } catch (e) {
      setProblem(e);
      setSaving(false);
    }
  };
  // Field codes with their own wording (e.g. "moreThanBalance") are explained in words.
  const fieldCodes = problem instanceof ApiError ? Object.values(problem.fields).flat() : [];
  const explained = fieldCodes.find((c) => messages?.[c]);
  return (
    <Card role="region" aria-label={title} className="mb-5 max-w-lg p-4">
      <h2 className="font-semibold text-brand-900">{title}</h2>
      {hint && <p className="mb-3 text-xs text-zinc-600">{hint}</p>}
      {children}
      {problem !== null && (
        <p role="alert" className="mt-4 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
          {explained ? messages![explained] : te(errorKey(problem))}
        </p>
      )}
      <div className="mt-4 flex gap-2">
        <Button disabled={!canSave || saving} onClick={() => void save()}>{saveText}</Button>
        <Button variant="ghost" onClick={onCancel}>{t("close")}</Button>
      </div>
    </Card>
  );
}
