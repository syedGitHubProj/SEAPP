"use client";

import { useTranslations } from "next-intl";
import { useState, type ReactNode } from "react";
import { Button, Card } from "@/components/ui";
import { api, ApiError, errorKey, useApiQuery } from "@/lib/api";
import type { StaffRoleDto, UserDto, WorkerDto } from "@/lib/api-types";
import { parseAmount } from "@/lib/catalog";
import { useCan } from "@/lib/session";

/** The roles staff can have. With an app login it is also what they can do in the app. */
export const STAFF_ROLES = ["Salesman", "Manager", "Admin"] as const;

const inputClass = "min-h-11 w-full rounded-xl border border-black/10 bg-white px-3 text-sm";

/**
 * Adds or edits a staff member: details, role, salary, commission (a % or a fixed amount per order), and (Admin only) their app login:
 * No, or Yes with a username and password. <c>link</c> adds an existing sign-in that has no staff record:
 * the new record takes over that login as it is.
 */
export function StaffForm({ worker, link, onDone, onCancel }: { worker: WorkerDto | null; link?: UserDto; onDone: () => void; onCancel: () => void }) {
  const t = useTranslations("workers");
  const tr = useTranslations("roles");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const isAdmin = useCan("users.manage");
  // Job roles for staff without an app login (Loader, Driver…), kept on the Staff page.
  const jobRoles = (useApiQuery<StaffRoleDto[]>("/api/workers/roles").data ?? []).map((r) => r.name);

  const [v, setV] = useState({
    name: worker?.name ?? link?.fullName ?? "",
    phone: worker?.phone ?? "",
    address: worker?.address ?? "",
    role: worker?.role ?? link?.role ?? "Salesman",
    monthlySalary: worker?.monthlySalary === null || worker === null ? "" : String(worker.monthlySalary),
    joinedOn: worker?.joinedOn ?? "",
    // One commission value: a % of the order total, or a fixed amount per order.
    commission: worker?.commissionFixed != null ? String(worker.commissionFixed) : worker?.commissionPercent != null ? String(worker.commissionPercent) : "",
  });
  const [commissionType, setCommissionType] = useState<"none" | "percent" | "fixed">(
    worker?.commissionFixed != null ? "fixed" : worker?.commissionPercent != null ? "percent" : "none",
  );
  const hasLogin = worker?.userId != null || link !== undefined;
  const [appLogin, setAppLogin] = useState(hasLogin);
  const [userName, setUserName] = useState(worker?.userName ?? link?.userName ?? "");
  const [password, setPassword] = useState("");
  const [saving, setSaving] = useState(false);
  const [problem, setProblem] = useState<unknown>(null);

  const set = (key: keyof typeof v) => (e: { target: { value: string } }) => setV((s) => ({ ...s, [key]: e.target.value }));
  const fieldErrors = problem instanceof ApiError ? problem.fields : {};
  const errorOf = (field: string) => {
    const code = fieldErrors[field]?.[0];
    return code ? (te.has(code) ? te(code) : te("checkFields")) : null;
  };
  const isAppRole = STAFF_ROLES.includes(v.role as (typeof STAFF_ROLES)[number]);
  // The app's roles, then the job roles; an older record keeps the role it has even if it's not listed.
  const roles: string[] = [...STAFF_ROLES, ...jobRoles];
  if (v.role && !roles.includes(v.role)) roles.push(v.role);
  // Only Salesman, Manager and Admin can sign in.
  const login = appLogin && isAppRole;
  const creatingLogin = login && !hasLogin;
  const valid = v.name.trim() !== "" && v.phone.trim() !== "" && v.role !== "" && (!creatingLogin || (userName.trim() !== "" && password !== ""));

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
      // Only the chosen kind is sent; the other is cleared.
      commissionPercent: commissionType === "percent" && v.commission ? (Number.isFinite(Number(v.commission)) ? Number(v.commission) : -1) : null,
      commissionFixed: commissionType === "fixed" && v.commission ? parseAmount(v.commission) ?? -1 : null,
      isActive: worker?.isActive ?? true,
      version: worker?.version ?? 0,
      // Only an Admin sends login details; a Manager leaves the login as it is.
      ...(link
        ? { appLogin: true, userId: link.id }
        : isAdmin
        ? {
            appLogin: login,
            userName: login ? userName : null,
            password: login && password ? password : null,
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
                {STAFF_ROLES.includes(r as (typeof STAFF_ROLES)[number]) ? `${tr(r.toLowerCase())} · ${t("withApp")}` : r}
              </option>
            ))}
          </select>,
          true,
          t("roleHint"),
        )}
        {field(t("address"), "address", <input className={inputClass} value={v.address} onChange={set("address")} />)}
        {field(t("salary"), "monthlySalary", <input className={inputClass} inputMode="numeric" value={v.monthlySalary} onChange={set("monthlySalary")} />)}
        {field(t("joined"), "joinedOn", <input type="date" className={inputClass} value={v.joinedOn} onChange={set("joinedOn")} />)}
        {field(
          t("commissionType"),
          "commissionType",
          <select
            className={inputClass}
            value={commissionType}
            onChange={(e) => {
              setCommissionType(e.target.value as typeof commissionType);
              setV((s) => ({ ...s, commission: "" }));
            }}
          >
            <option value="none">{t("commissionNone")}</option>
            <option value="percent">{t("commissionPercentOpt")}</option>
            <option value="fixed">{t("commissionFixedOpt")}</option>
          </select>,
          false,
          t("commissionHint"),
        )}
        {commissionType === "percent" &&
          field(t("commissionPercent"), "commissionPercent", <input className={inputClass} inputMode="decimal" value={v.commission} onChange={set("commission")} />, false, t("commissionPercentHint"))}
        {commissionType === "fixed" &&
          field(t("commissionFixed"), "commissionFixed", <input className={inputClass} inputMode="numeric" value={v.commission} onChange={set("commission")} />, false, t("commissionFixedHint"))}
      </div>

      <fieldset className="mt-4 rounded-xl border border-black/10 p-3">
        <legend className="px-1 text-sm font-semibold">{t("appLogin")}</legend>
        {link ? (
          <p className="text-sm text-zinc-600">{t("linkedLogin", { userName: link.userName })}</p>
        ) : !isAdmin ? (
          <p className="text-sm text-zinc-600">
            {hasLogin ? t("loginYesAs", { userName: worker?.userName ?? "" }) : t("loginNo")} {t("adminOnly")}
          </p>
        ) : (
          <>
            {!isAppRole ? (
              <p className="text-sm text-zinc-600">{t("noLoginForRole")}</p>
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
                {appLogin && (
                  <div className="mt-3 grid gap-3 sm:grid-cols-2">
                    {field(t("userName"), "userName", <input className={inputClass} autoComplete="off" value={userName} onChange={(e) => setUserName(e.target.value)} />, !hasLogin, hasLogin ? t("userNameHint") : t("userNameNewHint"))}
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
