import { Suspense } from "react";
import { PurchaseOrderDetail } from "./PurchaseOrderDetail";

// The factory order number comes from the URL (?number=PO-000032), read inside <Suspense>.
export default function PurchaseOrderViewPage() {
  return (
    <Suspense fallback={null}>
      <PurchaseOrderDetail />
    </Suspense>
  );
}
