import { Suspense } from "react";
import { ScheduleDelivery } from "./ScheduleDelivery";

// The Sale Order comes from the URL (?so=SO-000145), read inside <Suspense>.
export default function ScheduleDeliveryPage() {
  return (
    <Suspense fallback={null}>
      <ScheduleDelivery />
    </Suspense>
  );
}
