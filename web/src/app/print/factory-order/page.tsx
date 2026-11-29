"use client";

import { useSearchParams } from "next/navigation";
import { useTranslations } from "next-intl";
import { Suspense } from "react";
import { PdfPreview } from "@/components/PdfPreview";

function FactoryOrder() {
  const t = useTranslations("pdfPreview");
  const number = useSearchParams().get("number") ?? "";
  return (
    <PdfPreview
      title={t("factoryOrderTitle", { number })}
      src={`/api/purchase-orders/${encodeURIComponent(number)}/pdf`}
      backHref={`/factory-orders/view?number=${encodeURIComponent(number)}`}
      backText={t("backToFactoryOrder")}
    />
  );
}

// The factory order comes from the URL (?number=PO-000032), read inside <Suspense>.
export default function FactoryOrderPreviewPage() {
  return (
    <Suspense fallback={null}>
      <FactoryOrder />
    </Suspense>
  );
}
