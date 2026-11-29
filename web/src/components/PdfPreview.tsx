"use client";

import { ArrowLeft, Download, ExternalLink, Printer } from "lucide-react";
import Link from "next/link";
import { useTranslations } from "next-intl";
import { useRef } from "react";
import { Card, PageHeader } from "@/components/ui";

const buttonClass =
  "inline-flex min-h-11 items-center gap-2 rounded-xl border border-brand-700/30 bg-white px-4 text-sm font-semibold text-brand-800 hover:bg-brand-50";

/**
 * Shows a PDF (invoice, factory order) on screen first. From here it can be printed or downloaded;
 * nothing is saved until then. Phones that can't show a PDF inside the page get an Open button.
 */
export function PdfPreview({ title, src, backHref, backText }: { title: string; src: string; backHref: string; backText: string }) {
  const t = useTranslations("pdfPreview");
  const frame = useRef<HTMLIFrameElement>(null);
  const print = () => {
    // Prints the PDF from the preview; if the browser can't, it opens in its own tab to print from there.
    try {
      frame.current?.contentWindow?.focus();
      frame.current?.contentWindow?.print();
    } catch {
      window.open(src, "_blank", "noopener");
    }
  };
  return (
    <>
      <Link href={backHref} className="mb-3 inline-flex min-h-10 items-center gap-1 text-sm font-medium text-brand-700">
        <ArrowLeft className="size-4 rtl:rotate-180" /> {backText}
      </Link>
      <PageHeader
        title={title}
        subtitle={t("subtitle")}
        actions={
          <span className="flex flex-wrap gap-2">
            <button type="button" className={buttonClass} onClick={print}>
              <Printer className="size-4" /> {t("print")}
            </button>
            <a className={buttonClass} href={`${src}${src.includes("?") ? "&" : "?"}download=true`}>
              <Download className="size-4" /> {t("download")}
            </a>
            <a className={buttonClass} href={src} target="_blank" rel="noreferrer">
              <ExternalLink className="size-4" /> {t("open")}
            </a>
          </span>
        }
      />
      <Card className="overflow-hidden">
        <iframe ref={frame} src={src} title={title} className="h-[75vh] w-full bg-zinc-100" />
      </Card>
      <p className="mt-2 text-xs text-zinc-500">{t("phoneHint")}</p>
    </>
  );
}
