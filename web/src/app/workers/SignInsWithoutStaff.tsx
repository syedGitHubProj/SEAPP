"use client";

import { KeyRound, UserPlus } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState } from "react";
import { QuickAddForm } from "@/components/QuickAddForm";
import { SwitchActiveButton } from "@/components/SwitchActiveButton";
import { Badge, Button, Card } from "@/components/ui";
import { api, errorKey } from "@/lib/api";
import type { UserDto } from "@/lib/api-types";
import { useSession } from "@/lib/session";

/**
 * Admin only: sign-ins that have no Staff record (the first Admin, or logins made before the Staff page).
 * The Admin can reset their password, switch them off or on, or add them to Staff, after which they are
 * managed like everyone else.
 */
export function SignInsWithoutStaff({ users, onAddToStaff, onChanged }: { users: UserDto[]; onAddToStaff: (user: UserDto) => void; onChanged: () => void }) {
  const t = useTranslations("signIns");
  const tr = useTranslations("roles");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const { user: me } = useSession();
  const [resetting, setResetting] = useState<UserDto | null>(null);
  const [message, setMessage] = useState<{ tone: "ok" | "error"; text: string } | null>(null);
  const loose = users.filter((u) => u.staffId === null);
  if (loose.length === 0) return null;

  return (
    <Card role="region" aria-label={t("title")} className="mb-5 border-amber-200 bg-amber-50/40 p-4">
      <h2 className="font-semibold text-brand-900">{t("title")}</h2>
      <p className="mb-3 text-xs text-zinc-600">{t("hint")}</p>

      {resetting && (
        <QuickAddForm
          key={resetting.id}
          title={`${t("resetPassword")}: ${resetting.fullName}`}
          fields={[{ name: "password", label: t("newPassword"), required: true, type: "password", hint: t("passwordHint"), autoComplete: "new-password" }]}
          onSave={async (v) => {
            await api(`/api/admin/users/${resetting.id}/password`, { method: "POST", json: { password: v.password } });
            setMessage({ tone: "ok", text: t("passwordReset", { name: resetting.fullName }) });
            setResetting(null);
          }}
          onCancel={() => setResetting(null)}
        />
      )}
      {message && (
        <p role={message.tone === "error" ? "alert" : "status"} className={`mb-3 rounded-xl px-3 py-2 text-sm ${message.tone === "error" ? "bg-red-50 text-red-800" : "bg-brand-50 text-brand-800"}`}>
          {message.text}
        </p>
      )}

      <ul className="divide-y divide-black/5">
        {loose.map((u) => {
          const isMe = u.id === me?.id;
          return (
            <li key={u.id} className="flex flex-wrap items-center justify-between gap-2 py-2 text-sm">
              <span className="min-w-0">
                <span className="font-medium">{u.fullName}</span> {isMe && <Badge>{t("you")}</Badge>} {!u.isActive && <Badge>{tc("inactive")}</Badge>}
                <span className="block text-xs text-zinc-500">
                  {u.userName} · {tr.has(u.role.toLowerCase()) ? tr(u.role.toLowerCase()) : u.role}
                </span>
              </span>
              <span className="inline-flex flex-wrap gap-1">
                <Button variant="secondary" className="min-h-9 px-3" onClick={() => { setMessage(null); setResetting(null); onAddToStaff(u); }} aria-label={`${t("addToStaff")}: ${u.fullName}`}>
                  <UserPlus className="size-4" /> {t("addToStaff")}
                </Button>
                <Button variant="ghost" className="min-h-9 px-2" onClick={() => setResetting(u)} aria-label={`${t("resetPassword")}: ${u.fullName}`}>
                  <KeyRound className="size-4" />
                </Button>
                {!isMe && (
                  <SwitchActiveButton
                    name={u.fullName}
                    isActive={u.isActive}
                    confirmText={t("switchOffConfirm", { name: u.fullName })}
                    onSwitch={async (isActive) => {
                      setMessage(null);
                      try {
                        await api(`/api/admin/users/${u.id}/active`, { method: "PUT", json: { isActive } });
                        onChanged();
                      } catch (e) {
                        setMessage({ tone: "error", text: te(errorKey(e)) });
                      }
                    }}
                  />
                )}
              </span>
            </li>
          );
        })}
      </ul>
    </Card>
  );
}
