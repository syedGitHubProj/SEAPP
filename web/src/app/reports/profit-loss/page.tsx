"use client";

import { ReportsView } from "../ReportsView";

/** Older links to the profit and loss page open the reports with it selected. */
export default function ProfitLossPage() {
  return <ReportsView initial="profit-loss" />;
}
