import { readFileSync } from "node:fs";
import path from "node:path";
import { expect, type APIRequestContext, type Page } from "@playwright/test";

/** The sample staff from the API's seed-dev command (local only). */
export const staff = {
  admin: { userName: "admin", fullName: "Owner (Admin)" },
  manager: { userName: "manager", fullName: "Imran (Manager)" },
  salesman: { userName: "03001234567", fullName: "Bilal (Salesman)" },
} as const;

export type StaffRole = keyof typeof staff;

/** The local-only sample password, read from the API's development settings. */
export function devPassword(): string {
  const file = path.join(__dirname, "../../api/src/SellEase.Api/appsettings.Development.json");
  return JSON.parse(readFileSync(file, "utf8")).DevSeed.Password as string;
}

export const stateFile = (role: StaffRole) => `e2e/.auth/${role}.json`;

export async function signInByApi(request: APIRequestContext, role: StaffRole) {
  const response = await request.post("/api/auth/sign-in", { data: { userName: staff[role].userName, password: devPassword() } });
  expect(response.ok()).toBeTruthy();
}

export async function signInByForm(page: Page, userName: string, password: string) {
  await page.goto("/sign-in");
  await page.getByLabel("Username or phone number").fill(userName);
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: "Sign in" }).click();
}

/** A name nobody else will have, so tests can run again on the same database. */
export const unique = (prefix: string) => `${prefix} ${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;

export const randomPhone = () => `0300-${Math.floor(1_000_000 + Math.random() * 8_999_999)}`;

/** A real 1×1 PNG, small enough for any upload check. */
export const tinyPng = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==",
  "base64",
);

/** A date some days from today, as the date box wants it (yyyy-mm-dd). */
export const inDays = (days: number) => new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10);

/**
 * Places a Sale Order through the API as whoever `request` is signed in as: the Coffee Table Set
 * (LV-402) with its coffee table (×1, 40,000) and side table (×2, 7,000 each). Returns its number.
 */
export async function placeSaleOrder(request: APIRequestContext, advance = 15_000): Promise<string> {
  const design = await (await request.get("/api/catalog/designs/LV-402")).json();
  const customer = await (await request.post("/api/customers", { data: { name: unique("Test buyer"), phone: randomPhone() } })).json();
  const item = (name: string) => design.items.find((i: { name: string }) => i.name === name).id;
  const created = await request.post("/api/sale-orders", {
    data: {
      customerId: customer.id,
      deliveryDate: inDays(30),
      lines: [
        { group: 1, designId: design.id, designItemId: item("Coffee table"), quantity: 1, agreedUnitPrice: 40000 },
        { group: 1, designId: design.id, designItemId: item("Side table"), quantity: 2, agreedUnitPrice: 7000 },
      ],
      advance: advance ? { method: "cash", amount: advance } : null,
    },
  });
  expect(created.ok()).toBeTruthy();
  return (await created.json()).number as string;
}

/**
 * Takes a Sale Order to delivered (as a Manager): a factory order for all its items, goods received,
 * a delivery scheduled and marked delivered with a proof photo. Money still owed is noted with a reason.
 */
export async function completeOrder(request: APIRequestContext, number: string) {
  const so = await (await request.get(`/api/sale-orders/${number}`)).json();
  const factories = await (await request.get("/api/factories")).json();
  const po = await (await request.post("/api/purchase-orders", {
    data: { saleOrderNumber: number, factoryId: factories[0].id, expectedDate: inDays(10), lines: so.lines.map((l: { id: string }) => ({ saleOrderLineId: l.id, unitCost: 5000 })) },
  })).json();
  const received = await request.post("/api/goods-receipts", {
    data: { purchaseOrderNumber: po.number, lines: po.lines.map((l: { id: string }) => ({ purchaseOrderLineId: l.id, condition: "good" })) },
  });
  expect(received.ok()).toBeTruthy();
  const delivery = await (await request.post("/api/deliveries", { data: { saleOrderNumber: number, scheduledFor: inDays(2), address: "DHA" } })).json();
  const photo = await (await request.post("/api/documents/photos", { multipart: { file: { name: "proof.png", mimeType: "image/png", buffer: tinyPng } } })).json();
  const done = await request.post(`/api/deliveries/${delivery.number}/delivered`, {
    data: { receivedBy: "Customer", proofPhotoId: photo.id, owingReason: so.balance > 0 ? "Pays later" : null, version: delivery.version },
  });
  expect(done.ok()).toBeTruthy();
}
