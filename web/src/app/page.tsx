"use client";

import {
  AlertTriangle,
  BarChart3,
  CalendarCheck,
  CheckCircle2,
  ClipboardList,
  Factory,
  HandCoins,
  PackageCheck,
  Plus,
  Receipt,
  ShieldCheck,
  ShoppingCart,
  Truck,
  LayoutGrid,
  Wallet,
} from "lucide-react";
import Link from "next/link";
import { useFormatter, useTranslations } from "next-intl";
import type { ReactNode } from "react";
import { DesignImage } from "@/components/DesignArt";
import { OrderStatusBadge } from "@/components/StatusBadge";
import { Card, Money, PageHeader, StatCard } from "@/components/ui";
import { useApiQuery } from "@/lib/api";
import type {
  AuditDto,
  CategoryDto,
  DeliveryDto,
  DesignDto,
  ProfitLossDto,
  PurchaseOrderDto,
  ReportSummaryDto,
  SaleOrderSummaryDto,
  UserDto,
} from "@/lib/api-types";
import { artFor } from "@/lib/catalog";
import { useMoney, useRole, useSession } from "@/lib/session";

function ActionTile({ href, icon, title, hint, tone }: { href: string; icon: ReactNode; title: string; hint?: string; tone: string }) {
  return (
    <Link
      href={href}
      className="flex min-h-28 flex-col items-center justify-center gap-2 rounded-2xl border border-black/5 bg-white p-3 text-center shadow-sm transition hover:border-brand-300 hover:shadow"
    >
      <span className={`flex size-12 items-center justify-center rounded-2xl ${tone}`}>{icon}</span>
      <span className="text-sm font-semibold text-zinc-900">{title}</span>
      {hint && <span className="text-xs text-zinc-500">{hint}</span>}
    </Link>
  );
}

function SalesmanHome() {
  const t = useTranslations("dashboard");
  const { user, settings } = useSession();
  const featured = (useApiQuery<DesignDto[]>("/api/catalog/designs").data ?? []).slice(0, 6);
  const categoryName = new Map((useApiQuery<CategoryDto[]>("/api/catalog/categories").data ?? []).map((c) => [c.id, c.name]));
  // The API sends a Salesman only their own Sale Orders, newest first.
  const myOrders = useApiQuery<SaleOrderSummaryDto[]>("/api/sale-orders?take=3").data ?? [];
  const firstName = (user?.fullName ?? "").split(" ")[0];
  return (
    <>
      <PageHeader title={t("salesman.greeting", { name: firstName })} subtitle={settings ? t("salesman.subtitle", { business: settings.businessName }) : undefined} />
      <div className="grid grid-cols-2 gap-3 sm:grid-cols-4">
        <ActionTile href="/orders/new" icon={<ShoppingCart className="size-6" />} title={t("salesman.newSale")} tone="bg-brand-700 text-white" />
        <ActionTile href="/catalog" icon={<LayoutGrid className="size-6" />} title={t("salesman.catalog")} tone="bg-violet-100 text-violet-700" />
        <ActionTile href="/orders" icon={<ClipboardList className="size-6" />} title={t("salesman.myOrders")} tone="bg-sky-100 text-sky-700" />
        <ActionTile href="/orders" icon={<HandCoins className="size-6" />} title={t("salesman.receivePayment")} tone="bg-orange-100 text-orange-700" />
      </div>

      <section className="mt-6">
        <div className="mb-3 flex items-center justify-between">
          <h2 className="font-semibold text-brand-900">{t("salesman.browseDesigns")}</h2>
          <Link href="/catalog" className="text-sm font-medium text-brand-700">{t("viewAll")}</Link>
        </div>
        <ul className="grid grid-cols-3 gap-3 sm:grid-cols-6">
          {featured.map((d) => (
            <li key={d.id}>
              <Link href={`/catalog/${d.code}`} className="block overflow-hidden rounded-xl border border-black/5 bg-white shadow-sm">
                <DesignImage photoUrl={d.photos[0]?.url} category={artFor(categoryName.get(d.categoryId))} alt={d.name} className="aspect-square w-full" />
                <span className="block truncate px-2 py-1.5 text-xs font-medium">{d.name}</span>
              </Link>
            </li>
          ))}
        </ul>
      </section>

      <section className="mt-6">
        <h2 className="mb-3 font-semibold text-brand-900">{t("salesman.recentOrders")}</h2>
        <Card className="divide-y divide-black/5">
          {myOrders.length === 0 && <p className="p-4 text-sm text-zinc-600">{t("salesman.noOrders")}</p>}
          {myOrders.map((o) => (
            <Link key={o.id} href={`/orders/view?number=${o.number}`} className="flex items-center justify-between gap-3 p-4 hover:bg-brand-50/50">
              <div className="min-w-0">
                <div className="font-medium">{o.customerName}</div>
                <div className="truncate text-sm text-zinc-500">{o.number} · {o.items}</div>
              </div>
              <div className="text-end">
                <OrderStatusBadge status={o.status} />
                <div className="mt-1 text-xs text-zinc-500">{t("balance")}: <Money amount={o.balance} /></div>
              </div>
            </Link>
          ))}
        </Card>
      </section>
    </>
  );
}

/** Commission owed to salesmen, linking to the report that lists who is owed what. */
function CommissionOwed({ amount }: { amount: number | undefined }) {
  const t = useTranslations("dashboard");
  return (
    <Link
      href="/reports?r=commission"
      className="mt-3 flex items-center justify-between gap-3 rounded-2xl border border-black/5 bg-white p-4 text-sm shadow-sm hover:border-brand-300"
    >
      <span className="flex items-center gap-2 font-medium">
        <HandCoins className="size-5 text-amber-600" /> {t("commissionOwed")}
      </span>
      <span className="font-semibold">{amount === undefined ? "…" : <Money amount={amount} />}</span>
    </Link>
  );
}

function ManagerDashboard() {
  const t = useTranslations("dashboard");
  const money = useMoney();
  const late = useApiQuery<PurchaseOrderDto[]>("/api/purchase-orders?status=late").data ?? [];
  const waiting = useApiQuery<PurchaseOrderDto[]>("/api/purchase-orders?status=pendingApproval").data ?? [];
  const awaitingGoods = useApiQuery<PurchaseOrderDto[]>("/api/purchase-orders?status=awaitingGoods&take=300").data;
  const summary = useApiQuery<ReportSummaryDto>("/api/reports/summary").data;
  const scheduled = useApiQuery<DeliveryDto[]>("/api/deliveries?status=scheduled&take=300").data;
  const ready = useApiQuery<SaleOrderSummaryDto[]>("/api/sale-orders?status=received&take=300").data ?? [];
  const noTeam = (scheduled ?? []).filter((d) => d.team.length === 0);
  const date = useFormatter();
  return (
    <>
      <PageHeader title={t("manager.title")} subtitle={t("manager.subtitle")} />
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <StatCard icon={<ShoppingCart className="size-5" />} value={summary ? money(summary.salesThisWeek) : "…"} label={t("manager.salesWeek")} />
        <StatCard icon={<Wallet className="size-5" />} value={summary ? money(summary.collectionsThisWeek) : "…"} label={t("manager.collections")} tone="blue" />
        <StatCard icon={<Factory className="size-5" />} value={awaitingGoods === undefined ? "…" : String(awaitingGoods.length)} label={t("manager.factoryOrders")} tone="amber" />
        <StatCard icon={<Truck className="size-5" />} value={scheduled === undefined ? "…" : String(scheduled.length)} label={t("manager.pendingDeliveries")} tone="purple" />
      </div>
      <CommissionOwed amount={summary?.commissionOwed} />

      <div className="mt-6 grid grid-cols-2 gap-3 sm:grid-cols-4">
        <ActionTile href="/orders" icon={<CheckCircle2 className="size-6" />} title={t("manager.approveOrders")} hint={t("manager.approveOrdersHint")} tone="bg-brand-100 text-brand-700" />
        <ActionTile href="/factory-orders" icon={<Factory className="size-6" />} title={t("manager.factoryOrdersTile")} hint={t("manager.factoryOrdersHint")} tone="bg-orange-100 text-orange-700" />
        <ActionTile href="/receiving" icon={<PackageCheck className="size-6" />} title={t("manager.receiveStock")} hint={t("manager.receiveStockHint")} tone="bg-red-100 text-red-700" />
        <ActionTile href="/deliveries" icon={<Truck className="size-6" />} title={t("manager.deliver")} hint={t("manager.deliverHint")} tone="bg-brand-100 text-brand-700" />
        <ActionTile href="/expenses" icon={<Receipt className="size-6" />} title={t("manager.expenses")} hint={t("manager.expensesHint")} tone="bg-orange-100 text-orange-700" />
        <ActionTile href="/finance/cash-book" icon={<Wallet className="size-6" />} title={t("manager.cashInOut")} hint={t("manager.cashInOutHint")} tone="bg-brand-100 text-brand-700" />
        <ActionTile href="/reports" icon={<BarChart3 className="size-6" />} title={t("manager.reports")} hint={t("manager.reportsHint")} tone="bg-violet-100 text-violet-700" />
        <ActionTile href="/finance/cash-book" icon={<CalendarCheck className="size-6" />} title={t("manager.todaySummary")} hint={t("manager.todaySummaryHint")} tone="bg-brand-100 text-brand-700" />
      </div>

      <section className="mt-6">
        <h2 className="mb-3 font-semibold text-brand-900">{t("alerts")}</h2>
        <Card className="divide-y divide-black/5">
          {waiting.length > 0 && (
            <Link href="/factory-orders" className="flex items-start gap-3 p-4 hover:bg-brand-50/50">
              <Factory className="mt-0.5 size-5 shrink-0 text-amber-600" />
              <p className="text-sm font-medium">{t("manager.waitingApproval", { count: waiting.length })}</p>
            </Link>
          )}
          {late.map((p) => (
            <Link key={p.number} href={`/factory-orders/view?number=${p.number}`} className="flex items-start gap-3 p-4 hover:bg-brand-50/50">
              <AlertTriangle className="mt-0.5 size-5 shrink-0 text-red-600" />
              <p className="text-sm">{t("manager.lateFactory", { po: p.number, factory: p.factoryName, order: p.saleOrderNumber })}</p>
            </Link>
          ))}
          {ready.length > 0 && (
            <Link href="/deliveries" className="flex items-start gap-3 p-4 hover:bg-brand-50/50">
              <Truck className="mt-0.5 size-5 shrink-0 text-brand-700" />
              <p className="text-sm font-medium">{t("manager.readyToSchedule", { count: ready.length })}</p>
            </Link>
          )}
          {noTeam.map((d) => (
            <Link key={d.id} href={`/deliveries/view?number=${d.number}`} className="flex items-start gap-3 p-4 hover:bg-brand-50/50">
              <Truck className="mt-0.5 size-5 shrink-0 text-amber-600" />
              <p className="text-sm">
                {t("manager.deliveryNoTeam", { delivery: d.number, order: d.saleOrderNumber, date: date.dateTime(new Date(`${d.scheduledFor}T00:00:00`), { dateStyle: "medium" }) })}
              </p>
            </Link>
          ))}
          <div className="flex items-start gap-3 p-4">
            <Receipt className="mt-0.5 size-5 shrink-0 text-amber-600" />
            <p className="text-sm">{t("manager.expenseWaiting")}</p>
          </div>
        </Card>
      </section>
    </>
  );
}

function AdminDashboard() {
  const t = useTranslations("dashboard");
  const tl = useTranslations("auditLog");
  const money = useMoney();
  const format = useFormatter();
  // All from the books and records.
  const summary = useApiQuery<ReportSummaryDto>("/api/reports/summary").data;
  const pnl = useApiQuery<ProfitLossDto>("/api/reports/profit-loss").data;
  const activeUsers = (useApiQuery<UserDto[]>("/api/admin/users").data ?? []).filter((u) => u.isActive).length;
  const recent = useApiQuery<AuditDto[]>("/api/admin/audit?take=6").data ?? [];
  const value = (n: number | undefined) => (n === undefined ? "…" : money(n));
  return (
    <>
      <PageHeader title={t("admin.title")} subtitle={t("admin.subtitle")} />
      <div className="grid grid-cols-2 gap-3 lg:grid-cols-4">
        <StatCard icon={<BarChart3 className="size-5" />} value={value(summary?.netProfitThisMonth)} label={t("admin.netProfitMonth")} />
        <StatCard icon={<HandCoins className="size-5" />} value={value(summary?.receivables)} label={t("admin.receivables")} tone="amber" />
        <StatCard icon={<Factory className="size-5" />} value={value(summary?.payables)} label={t("admin.payables")} tone="red" />
        <StatCard icon={<Wallet className="size-5" />} value={value(summary?.cashToday)} label={t("admin.cashToday")} tone="blue" />
      </div>
      <CommissionOwed amount={summary?.commissionOwed} />

      <div className="mt-6 grid gap-4 lg:grid-cols-2">
        <Card className="p-4">
          <div className="mb-3 flex items-center justify-between">
            <h2 className="font-semibold text-brand-900">{t("admin.margins")}</h2>
            <Link href="/reports" className="text-sm font-medium text-brand-700">{t("viewAll")}</Link>
          </div>
          <dl className="grid grid-cols-2 gap-3 text-sm">
            <div className="rounded-xl bg-brand-50 p-3"><dt className="text-zinc-600">{t("admin.grossMargin")}</dt><dd className="text-xl font-semibold">{pnl ? `${pnl.grossMarginPct}%` : "…"}</dd></div>
            <div className="rounded-xl bg-brand-50 p-3"><dt className="text-zinc-600">{t("admin.operatingMargin")}</dt><dd className="text-xl font-semibold">{pnl ? `${pnl.operatingMarginPct}%` : "…"}</dd></div>
          </dl>
          <Link href="/workers" className="mt-4 flex items-center gap-3 rounded-xl border border-black/5 p-3 text-sm hover:bg-sand-50">
            <ShieldCheck className="size-5 text-brand-700" />
            {t("admin.activeUsers", { count: activeUsers })}
          </Link>
        </Card>
        <Card className="p-4">
          <h2 className="mb-3 font-semibold text-brand-900">{t("admin.recentActivity")}</h2>
          <ul className="space-y-3 text-sm">
            {recent.map((e) => (
              <li key={e.id} className="flex justify-between gap-3">
                <span className="min-w-0">
                  <span className="font-medium">{e.userName ?? tl("system")}</span>{" "}
                  {tl.has(`actions.${e.action}`) ? tl(`actions.${e.action}`) : e.action}{" "}
                  {tl.has(`types.${e.entityType}`) ? tl(`types.${e.entityType}`) : e.entityType}
                  {e.label && <span className="text-zinc-600">: {e.label}</span>}
                </span>
                <span className="shrink-0 text-xs text-zinc-500">{format.dateTime(new Date(e.at), { dateStyle: "short", timeStyle: "short" })}</span>
              </li>
            ))}
          </ul>
        </Card>
      </div>
      <div className="mt-6 grid grid-cols-2 gap-3 sm:grid-cols-4">
        <ActionTile href="/orders" icon={<ClipboardList className="size-6" />} title={t("admin.allOrders")} tone="bg-sky-100 text-sky-700" />
        <ActionTile href="/finance/cash-book" icon={<Wallet className="size-6" />} title={t("manager.cashInOut")} tone="bg-brand-100 text-brand-700" />
        <ActionTile href="/reports" icon={<BarChart3 className="size-6" />} title={t("manager.reports")} tone="bg-violet-100 text-violet-700" />
        <ActionTile href="/workers" icon={<Plus className="size-6" />} title={t("admin.manageUsers")} tone="bg-orange-100 text-orange-700" />
      </div>
    </>
  );
}

export default function HomePage() {
  const role = useRole();
  if (role === "manager") return <ManagerDashboard />;
  if (role === "admin") return <AdminDashboard />;
  return <SalesmanHome />;
}
