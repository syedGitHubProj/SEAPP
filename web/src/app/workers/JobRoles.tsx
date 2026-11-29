"use client";

import { Pencil, Plus } from "lucide-react";
import { useTranslations } from "next-intl";
import { useState } from "react";
import { QuickAddForm } from "@/components/QuickAddForm";
import { SwitchActiveButton } from "@/components/SwitchActiveButton";
import { Badge, Button, Card } from "@/components/ui";
import { api, errorKey, useApiQuery } from "@/lib/api";
import type { StaffRoleDto } from "@/lib/api-types";

/**
 * Job roles for staff who don't use the app (Loader, Driver, Carpenter…). Salesman, Manager and Admin
 * are the app's own roles and always there. Renaming a role renames it for the staff who have it.
 */
export function JobRoles({ onClose, onChanged }: { onClose: () => void; onChanged: () => void }) {
  const t = useTranslations("jobRoles");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const { data, reload } = useApiQuery<StaffRoleDto[]>("/api/workers/roles?includeInactive=true");
  const [editing, setEditing] = useState<{ mode: "add" } | { mode: "edit"; role: StaffRoleDto } | null>(null);
  const [problem, setProblem] = useState<unknown>(null);
  const roles = data ?? [];
  const nextOrder = Math.max(0, ...roles.map((r) => r.sortOrder)) + 10;
  const done = () => {
    setEditing(null);
    reload();
    onChanged();
  };

  return (
    <Card role="region" aria-label={t("title")} className="mb-5 p-4">
      <div className="mb-2 flex flex-wrap items-center justify-between gap-2">
        <h2 className="font-semibold text-brand-900">{t("title")}</h2>
        <span className="flex gap-2">
          {editing === null && (
            <Button variant="secondary" onClick={() => setEditing({ mode: "add" })}>
              <Plus className="size-4" /> {t("add")}
            </Button>
          )}
          <Button variant="ghost" onClick={onClose}>{t("close")}</Button>
        </span>
      </div>
      <p className="mb-3 text-xs text-zinc-500">{t("hint")}</p>

      {editing !== null && (
        <QuickAddForm
          key={editing.mode === "edit" ? editing.role.id : "add"}
          title={editing.mode === "edit" ? t("editTitle") : t("addTitle")}
          initial={editing.mode === "edit" ? { name: editing.role.name } : {}}
          fields={[{ name: "name", label: t("name"), required: true, autoComplete: "off", placeholder: t("example") }]}
          onSave={async (v) => {
            if (editing.mode === "edit") {
              const r = editing.role;
              await api(`/api/workers/roles/${r.id}`, { method: "PUT", json: { name: v.name, sortOrder: r.sortOrder, isActive: r.isActive, version: r.version } });
            } else {
              await api("/api/workers/roles", { method: "POST", json: { name: v.name, sortOrder: nextOrder } });
            }
            done();
          }}
          onCancel={() => setEditing(null)}
        />
      )}

      {problem !== null && (
        <p role="alert" className="mb-3 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
          {te(errorKey(problem))}
        </p>
      )}

      <ul className="divide-y divide-black/5 text-sm">
        {["Salesman", "Manager", "Admin"].map((r) => (
          <li key={r} className="flex items-center justify-between gap-2 py-2">
            <span className="font-medium">{r}</span>
            <Badge tone="blue">{t("appRole")}</Badge>
          </li>
        ))}
        {roles.map((r) => (
          <li key={r.id} className="flex items-center justify-between gap-2 py-2">
            <span className={r.isActive ? "font-medium" : "text-zinc-400"}>
              {r.name} {!r.isActive && <Badge>{tc("inactive")}</Badge>}
            </span>
            <span className="inline-flex gap-1">
              <Button variant="ghost" className="min-h-9 px-2" aria-label={`${tc("edit")} ${r.name}`} onClick={() => setEditing({ mode: "edit", role: r })}>
                <Pencil className="size-4" />
              </Button>
              <SwitchActiveButton
                name={r.name}
                isActive={r.isActive}
                confirmText={t("switchOffConfirm", { name: r.name })}
                onSwitch={async (isActive) => {
                  setProblem(null);
                  try {
                    await api(`/api/workers/roles/${r.id}`, { method: "PUT", json: { name: r.name, sortOrder: r.sortOrder, isActive, version: r.version } });
                    reload();
                    onChanged();
                  } catch (e) {
                    setProblem(e);
                  }
                }}
              />
            </span>
          </li>
        ))}
      </ul>
    </Card>
  );
}
