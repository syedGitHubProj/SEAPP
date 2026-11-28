import { Suspense } from "react";
import { OrderDone } from "./OrderDone";

// The Sale Order number comes from the URL (?number=SO-000145), read inside <Suspense>.
export default function OrderDonePage() {
  return (
    <Suspense fallback={null}>
      <OrderDone />
    </Suspense>
  );
}
