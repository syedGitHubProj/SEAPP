"use client";

import { useTranslations } from "next-intl";
import type { FulfilmentStatus } from "@/data/sample";
import type { DeliveryStatus, PurchaseOrderStatus, SalePaymentStatus } from "@/lib/api-types";
import { Badge, type Tone } from "./ui";

const orderTones: Record<FulfilmentStatus, Tone> = {
  draft: "gray",
  confirmed: "blue",
  factoryOrdered: "purple",
  inProduction: "amber",
  received: "blue",
  readyForDelivery: "green",
  delivered: "green",
  closed: "gray",
  cancelled: "red",
};

export function OrderStatusBadge({ status }: { status: FulfilmentStatus }) {
  const t = useTranslations("orderStatus");
  return <Badge tone={orderTones[status]}>{t(status)}</Badge>;
}

const paymentTones: Record<SalePaymentStatus, Tone> = { unpaid: "red", partial: "amber", paid: "green", refunded: "gray" };

export function PaymentStatusBadge({ status }: { status: SalePaymentStatus }) {
  const t = useTranslations("paymentStatus");
  return <Badge tone={paymentTones[status]}>{t(status)}</Badge>;
}

const poTones: Record<PurchaseOrderStatus | "late", Tone> = {
  pendingApproval: "amber",
  rejected: "red",
  ordered: "blue",
  inProduction: "purple",
  partlyReceived: "amber",
  late: "red",
  received: "green",
  cancelled: "gray",
};

/** A factory order's status; pass "late" for one past its expected date. */
export function PoStatusBadge({ status }: { status: PurchaseOrderStatus | "late" }) {
  const t = useTranslations("poStatus");
  return <Badge tone={poTones[status]}>{t(status)}</Badge>;
}

const deliveryTones: Record<DeliveryStatus, Tone> = {
  scheduled: "blue",
  delivered: "green",
  cancelled: "gray",
};

export function DeliveryStatusBadge({ status }: { status: DeliveryStatus }) {
  const t = useTranslations("deliveryStatus");
  return <Badge tone={deliveryTones[status]}>{t(status)}</Badge>;
}
