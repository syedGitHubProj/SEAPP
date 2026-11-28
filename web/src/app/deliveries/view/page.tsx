import { Suspense } from "react";
import { DeliveryDetail } from "./DeliveryDetail";

// The delivery number comes from the URL (?number=DL-000012), read inside <Suspense>.
export default function DeliveryViewPage() {
  return (
    <Suspense fallback={null}>
      <DeliveryDetail />
    </Suspense>
  );
}
