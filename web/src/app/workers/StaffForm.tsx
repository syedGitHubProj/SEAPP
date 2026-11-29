"use client";

import { useTranslations } from "next-intl";
import { useState, type ReactNode } from "react";
import { Button, Card } from "@/components/ui";
import { api, ApiError, errorKey, useApiQuery } from "@/lib/api";
import type { StaffLoginDto, WorkerDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { useCan } from "@/lib/session";

/** The roles staff can have. With an app login it is also what they can do in the app. */
export const STAFF_ROLES = ["Salesman", "Manager", "Admin"] as const;

const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";

/**
 * Adds or edits a staff member: details, role, salary, commission, and (Admin only) their app login:
 * No, or Yes with a username and password (or one of the existing logins).
 */
export function StaffForm({ worker, onDone, onCancel }: { worker: WorkerDto | null; onDone: () => void; onCancel: () => void }) {
  const t = useTranslations("workers");
  const tr = useTranslations("roles");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const isAdmin = useCan("users.manage");
  const logins = useApiQuery<StaffLoginDto[]>(isAdmin ? "/api/workers/logins" : null).data ?? [];
  // Logins nobody's staff record uses yet (e.g. accounts made before the Staff page could make them).
  const freeLogins = logins.filter((l) => l.staffId === null);

  const [v, setV] = useState({
    name: worker?.name ?? "",
    phone: worker?.phone ?? "",
    address: worker?.address ?? "",
    role: worker?.role ?? "Salesman",
    monthlySalary: worker?.monthlySalary === null || worker === null ? "" : String(worker.monthlySalary),
    joinedOn: worker?.joinedOn ?? "",
    commissionPercent: worker?.commissionPercent === null || worker === null ? "" : String(worker.commissionPercent),
  });
  const hasLogin = worker?.userId != null;
  const [appLogin, setAppLogin] = useState(hasLogin);
  const [source, setSource] = useState<"new" | "existing">("new");
  const [existingId, setExistingId] = useState("");
  const [userName, setUserName] = useState(worker?.userName ?? "");
  const [password, setPassword] = useState("");
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<unknown>(null);

  const set = (key: keyof typeof v) => (e: { target: { value: string } }) => setV((s) => ({ ...s, [key]: e.target.value }));
  const fieldErrors = problem instanceof ApiError ? problem.fields : {};
  const errorOf = (field: string) => {
    const code = fieldErrors[field]?.[0];
    return code ? (te.has(code) ? te(code) : te("checkFields")) : null;
  };
  // An older record may have a role from before the list (e.g. Loader): keep offering it.
  const roles: string[] = STAFF_ROLES.includes(v.role as (typeof STAFF_ROLES)[number]) ? [...STAFF_ROLES] : [v.role, ...STAFF_ROLES];
  const creatingLogin = appLogin && !hasLogin && source === "new";
  const valid =
    v.name.trim() !== "" &&
    v.phone.trim() !== "" &&
    v.role !== "" &&
    (!creatingLogin || (userName.trim() !== "" && password !== "")) &&
    (!appLogin || hasLogin || source === "new" || existingId !== "");

  const save = async () => {
    setSaving(true);
    setProblem(null);
    const body = {
      name: v.name,
      phone: v.phone,
      address: v.address,
      role: v.role,
      // Typed amounts that aren't numbers go as -1, so the API reports them next to the field.
      monthlySalary: v.monthlySalary ? parseAmount(v.monthlySalary) ?? -1 : null,
      joinedOn: v.joinedOn || null,
      commissionPercent: v.commissionPercent ? (Number.isFinite(Number(v.commissionPercent)) ? Number(v.commissionPercent) : -1) : null,
      isActive: worker?.isActive ?? true,
      version: worker?.version ?? 0,
      // Only an Admin sends login details; a Manager leaves the login as it is.
      ...(isAdmin
        ? {
            appLogin,
            userId: appLogin && !hasLogin && source === "existing" ? existingId : null,
            userName: appLogin && (hasLogin || source === "new") ? userName : null,
            password: appLogin && password ? password : null,
          }
        : {}),
    };
    try {
      if (worker) await api(`/api/workers/${worker.id}`, { method: "PUT", json: body });
      else await api("/api/workers", { method: "POST", json: body });
      onDone();
    } catch (e) {
      setProblem(e);
      setSaving(false);
    }
  };

  const field = (label: string, name: string, control: ReactNode, required = false, hint?: string) => (
    <label className="text-sm">
      <span className="mb-1 block font-medium">
        {label}
        {required && " *"}
      </span>
      {control}
      {errorOf(name) ? <span className="mt-1 block text-xs text-red-700">{errorOf(name)}</span> : hint && <span className="mt-1 block text-xs text-zinc-500">{hint}</span>}
    </label>
  );

  return (
    <Card role="region" aria-label={worker ? t("editTitle") : t("addTitle")} className="mb-5 p-4">
      <h2 className="mb-3 font-semibold text-brand-900">{worker ? t("editTitle") : t("addTitle")}</h2>
      <div className="grid gap-3 sm:grid-cols-2">
        {field(t("name"), "name", <input className={inputClass} autoComplete="off" value={v.name} onChange={set("name")} />, true)}
        {field(t("phone"), "phone", <input className={inputClass} inputMode="tel" placeholder="03xx-xxxxxxx" value={v.phone} onChange={set("phone")} />, true)}
        {field(
          t("role"),
          "role",
          <select className={inputClass} value={v.role} onChange={set("role")}>
            {roles.map((r) => (
              <option key={r} value={r}>
                {STAFF_ROLES.includes(r as (typeof STAFF_ROLES)[number]) ? tr(r.toLowerCase()) : r}
              </option>
            ))}
          </select>,
          true,
        )}
        {field(t("address"), "address", <input className={inputClass} value={v.address} onChange={set("address")} />)}
        {field(t("salary"), "monthlySalary", <input className={inputClass} inputMode="numeric" value={v.monthlySalary} onChange={set("monthlySalary")} />)}
        {field(t("joined"), "joinedOn", <input type="date" className={inputClass} value={v.joinedOn} onChange={set("joinedOn")} />)}
        {field(
          t("commission"),
          "commissionPercent",
          <input className={inputClass} inputMode="decimal" value={v.commissionPercent} onChange={set("commissionPercent")} />,
          false,
          t("commissionHint"),
        )}
      </div>

      <fieldset className="mt-4 rounded-xl border border-black/10 p-3">
        <legend className="px-1 text-sm font-semibold">{t("appLogin")}</legend>
        {!isAdmin ? (
          <p className="text-sm text-zinc-600">
            {hasLogin ? t("loginYesAs", { userName: worker?.userName ?? "" }) : t("loginNo")} {t("adminOnly")}
          </p>
        ) : (
          <>
            <div role="radiogroup" aria-label={t("appLogin")} className="flex gap-2">
              {[false, true].map((yes) => (
                <button
                  key={String(yes)}
                  type="button"
                  role="radio"
                  aria-checked={appLogin === yes}
                  onClick={() => setAppLogin(yes)}
                  className={`min-h-10 rounded-xl px-4 text-sm font-medium ${appLogin === yes ? "bg-brand-700 text-white" : "border border-black/10 bg-white"}`}
                >
                  {yes ? tc("yes") : tc("no")}
                </button>
              ))}
            </div>
            <p className="mt-2 text-xs text-zinc-500">{appLogin ? t("loginYesHint") : hasLogin ? t("loginOffHint") : t("loginNoHint")}</p>

            {appLogin && !hasLogin && freeLogins.length > 0 && (
              <div role="radiogroup" aria-label={t("loginSource")} className="mt-3 flex flex-wrap gap-2 text-sm">
                {(["new", "existing"] as const).map((s) => (
                  <label key={s} className="flex min-h-10 items-center gap-2">
                    <input type="radio" name="loginSource" checked={source === s} onChange={() => setSource(s)} className="size-4 accent-brand-700" />
                    {t(s === "new" ? "newLogin" : "existingLogin")}
                  </label>
                ))}
              </div>
            )}

            {appLogin && !hasLogin && source === "existing" && freeLogins.length > 0 && (
              <div className="mt-3">
                {field(
                  t("existingLogin"),
                  "userId",
                  <select className={inputClass} value={existingId} onChange={(e) => setExistingId(e.target.value)}>
                    <option value="">{t("chooseLogin")}</option>
                    {freeLogins.map((l) => (
                      <option key={l.id} value={l.id}>
                        {l.fullName} ({l.userName})
                      </option>
                    ))}
                  </select>,
                  true,
                )}
              </div>
            )}

            {appLogin && (hasLogin || source === "new" || freeLogins.length === 0) && (
              <div className="mt-3 grid gap-3 sm:grid-cols-2">
                {field(t("userName"), "userName", <input className={inputClass} autoComplete="off" value={userName} onChange={(e) => setUserName(e.target.value)} />, !hasLogin, t("userNameHint"))}
                {field(
                  hasLogin ? t("newPassword") : t("password"),
                  "password",
                  <input type="password" className={inputClass} autoComplete="new-password" value={password} onChange={(e) => setPassword(e.target.value)} />,
                  !hasLogin,
                  hasLogin ? t("newPasswordHint") : t("passwordHint"),
                )}
              </div>
            )}
          </>
        )}
      </fieldset>

      {problem !== null && (
        <p role="alert" className="mt-4 rounded-xl bg-red-50 px-3 py-2 text-sm text-red-800">
          {fieldErrors.appLogin?.[0] && te.has(fieldErrors.appLogin[0]) ? te(fieldErrors.appLogin[0]) : te(errorKey(problem))}
        </p>
      )}
      <div className="mt-4 flex gap-2">
        <Button disabled={!valid || saving} onClick={() => void save()}>
          {tc("save")}
        </Button>
        <Button variant="ghost" onClick={onCancel}>
          {tc("cancel")}
        </Button>
      </div>
    </Card>
  );
}
