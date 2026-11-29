"use client";

import { useSearchParams } from "next/navigation";
import { useTranslations } from "next-intl";
import { Suspense } from "react";
import { PdfPreview } from "@/components/PdfPreview";

function Invoice() {
  const t = useTranslations("pdfPreview");
  const number = useSearchParams().get("number") ?? "";
  return (
    <PdfPreview
      title={t("invoiceTitle", { number })}
      src={`/api/sale-orders/${encodeURIComponent(number)}/invoice`}
      backHref={`/orders/view?number=${encodeURIComponent(number)}`}
      backText={t("backToOrder")}
    />
  );
}

// The Sale Order comes from the URL (?number=SO-000145), read inside <Suspense>.
export default function InvoicePreviewPage() {
  return (
    <Suspense fallback={null}>
      <Invoice />
    </Suspense>
  );
}
