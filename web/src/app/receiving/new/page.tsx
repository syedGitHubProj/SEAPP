import { Suspense } from "react";
import { NewReceipt } from "./NewReceipt";

// The factory order comes from the URL (?po=PO-000032), read inside <Suspense>.
export default function NewReceiptPage() {
  return (
    <Suspense fallback={null}>
      <NewReceipt />
    </Suspense>
  );
}
