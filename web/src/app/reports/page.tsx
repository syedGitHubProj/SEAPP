"use client";

import { useSearchParams } from "next/navigation";
import { Suspense } from "react";
import { REPORTS, ReportsView, type ReportKind } from "./ReportsView";

function FromUrl() {
  const asked = useSearchParams().get("r");
  const initial = REPORTS.includes(asked as ReportKind) ? (asked as ReportKind) : "profit-loss";
  return <ReportsView initial={initial} />;
}

// The report to open comes from the URL (?r=balance-sheet), read inside <Suspense>.
export default function ReportsPage() {
  return (
    <Suspense fallback={null}>
      <FromUrl />
    </Suspense>
  );
}
