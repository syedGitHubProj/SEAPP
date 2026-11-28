"use client";

/**
 * Browser-only state for the parts that are still a prototype until Phase 3: the Sale Order being
 * built, and Sale Orders and factory orders created during the demo. Kept in localStorage so a page
 * refresh doesn't lose them. Customers, factories, the catalogue and sign-in now come from the API.
 */
import { useMemo, useSyncExternalStore } from "react";
import {
  purchaseOrders as samplePurchaseOrders,
  salesOrders as sampleSalesOrders,
  type FulfilmentStatus,
  type PurchaseOrder,
  type SalesOrder,
} from "@/data/sample";
import type { ArtKind } from "@/lib/catalog";
import { findPoLine } from "@/lib/purchasing";

/** One chosen item, e.g. "Side table ×2", with its catalogue price and the price agreed per piece. */
export interface DraftLine {
  /** The design's item (null for an "other item"). */
  designItemId: string | null;
  name: string;
  quantity: number;
  /** Catalogue price per piece; null when hidden from a Salesman. */
  listUnitPrice: number | null;
  /** Price per piece agreed with the customer (may be below the catalogue price). */
  agreedUnitPrice: number;
}

/**
 * One design (with the items chosen from it) or one "other item" in the Sale Order being built.
 * It keeps a snapshot of names and prices for the screen; the API looks the catalogue up again
 * when the order is saved.
 */
export interface DraftItem {
  id: string;
  designId: string | null;
  otherItemId: string | null;
  designCode: string;
  designName: string;
  art: ArtKind;
  photoUrl: string | null;
  materialId: string | null;
  materialName: string | null;
  colorId: string | null;
  colorName: string | null;
  colorHex: string | null;
  lines: DraftLine[];
}

export interface NewCustomer {
  name: string;
  phone: string;
  address: string;
}

export interface Draft {
  items: DraftItem[];
  customerId: string | null;
  customerName: string | null;
  newCustomer: NewCustomer | null;
  deliveryDate: string;
}

interface State {
  draft: Draft;
  /** Factory orders created in this demo (newest first). Sample data until Phase 3b. */
  purchases: PurchaseOrder[];
}

// v5: each chosen item has its own agreed price; Sale Orders are saved by the API (older saved drafts are ignored).
const STORAGE_KEY = "sellease-prototype-v5";

const emptyDraft: Draft = { items: [], customerId: null, customerName: null, newCustomer: null, deliveryDate: "" };
const initialState: State = { draft: emptyDraft, purchases: [] };

function load(): State {
  if (typeof window === "undefined") return initialState;
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY);
    return raw ? { ...initialState, ...(JSON.parse(raw) as Partial<State>) } : initialState;
  } catch {
    return initialState;
  }
}

let state: State | null = null;
const listeners = new Set<() => void>();

function current(): State {
  if (state === null) state = load();
  return state;
}

function update(change: (s: State) => State) {
  state = change(current());
  try {
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(state));
  } catch {
    // Storage blocked (private window): the demo still works until refresh.
  }
  listeners.forEach((l) => l());
}

function subscribe(listener: () => void) {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

function useStore<T>(select: (s: State) => T): T {
  return useSyncExternalStore(
    subscribe,
    () => select(current()),
    () => select(initialState),
  );
}

export const useDraft = () => useStore((s) => s.draft);
/** Only the factory orders created in this demo (newest first). */
export const useCreatedPurchaseOrders = () => useStore((s) => s.purchases);

/** Factory orders: demo-created first, then the sample ones. */
export function usePurchaseOrders(): PurchaseOrder[] {
  const created = useStore((s) => s.purchases);
  return useMemo(() => [...created, ...samplePurchaseOrders], [created]);
}

/**
 * The sample Sale Orders the prototype factory-order screens still use until Phase 3b
 * (real Sale Orders come from the API). A confirmed order shows as "Factory ordered" once any
 * of its lines is on a factory order.
 */
export function useSampleSalesOrders(): SalesOrder[] {
  const pos = usePurchaseOrders();
  return useMemo(
    () =>
      sampleSalesOrders.map((so) => {
        const ordered = so.lines.some((l) => findPoLine(so.number, l.id, pos));
        const status: FulfilmentStatus = so.status === "confirmed" && ordered ? "factoryOrdered" : so.status;
        return status === so.status ? so : { ...so, status };
      }),
    [pos],
  );
}

export function addDraftItem(item: Omit<DraftItem, "id">) {
  const id = `${item.designCode || item.otherItemId}-${Date.now()}`;
  update((s) => ({ ...s, draft: { ...s.draft, items: [...s.draft.items, { ...item, id }] } }));
}

export function removeDraftItem(id: string) {
  update((s) => ({ ...s, draft: { ...s.draft, items: s.draft.items.filter((i) => i.id !== id) } }));
}

export function updateDraft(patch: Partial<Draft>) {
  update((s) => ({ ...s, draft: { ...s.draft, ...patch } }));
}

/** Starts a new, empty Sale Order (after one is saved). */
export function clearDraft() {
  update((s) => ({ ...s, draft: emptyDraft }));
}

export function createPurchaseOrder(po: PurchaseOrder) {
  update((s) => ({ ...s, purchases: [po, ...s.purchases] }));
}

/** Short description of a design's choices, e.g. "Teak · Walnut". */
export const draftItemOptions = (item: DraftItem) => [item.materialName, item.colorName].filter(Boolean).join(" · ");

/** A chosen item as shown, e.g. "Side table ×2". */
export const draftLineLabel = (line: DraftLine) => (line.quantity > 1 ? `${line.name} ×${line.quantity}` : line.name);

export const draftItemTotal = (item: DraftItem) => item.lines.reduce((sum, l) => sum + l.agreedUnitPrice * l.quantity, 0);

/** Catalogue total of the chosen items; null when prices are hidden. */
export const draftItemListTotal = (item: DraftItem) =>
  item.lines.some((l) => l.listUnitPrice === null) ? null : item.lines.reduce((sum, l) => sum + (l.listUnitPrice ?? 0) * l.quantity, 0);

export const draftTotal = (draft: Draft) => draft.items.reduce((sum, i) => sum + draftItemTotal(i), 0);

/** The lines the API needs to save the Sale Order: one per chosen item, grouped by design. */
export function draftToOrderLines(draft: Draft) {
  return draft.items.flatMap((item, index) =>
    item.lines.map((l) => ({
      group: index + 1,
      designId: item.designId,
      designItemId: l.designItemId,
      materialId: item.materialId,
      colorId: item.colorId,
      otherItemId: item.otherItemId,
      quantity: l.quantity,
      agreedUnitPrice: l.agreedUnitPrice,
    })),
  );
}
