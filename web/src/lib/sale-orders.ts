import type { SaleLineDto } from "./api-types";

/** A Sale Order's lines grouped as they were chosen: one design (or other item) with its items. */
export interface LineGroup {
  group: number;
  /** The design's name, or the other item's name. */
  title: string;
  designCode: string | null;
  /** e.g. "Teak · Walnut". */
  options: string;
  lines: SaleLineDto[];
  total: number;
}

export function groupLines(lines: SaleLineDto[]): LineGroup[] {
  const groups = new Map<number, SaleLineDto[]>();
  for (const l of [...lines].sort((a, b) => a.lineNo - b.lineNo)) {
    groups.set(l.group, [...(groups.get(l.group) ?? []), l]);
  }
  return [...groups.entries()].map(([group, ls]) => ({
    group,
    title: ls[0].designName ?? ls[0].itemName,
    designCode: ls[0].designCode,
    options: [ls[0].materialName, ls[0].colorName].filter(Boolean).join(" · "),
    lines: ls,
    total: ls.reduce((sum, l) => sum + l.total, 0),
  }));
}

/** What was bought, e.g. "Shandar Bedroom Set, Mirror". */
export const orderItemsSummary = (lines: SaleLineDto[]) => groupLines(lines).map((g) => g.title).join(", ");

/** How much below the catalogue price the agreed prices are (0 if none, or prices are hidden). */
export const discountOf = (lines: SaleLineDto[]) =>
  lines.reduce((sum, l) => sum + (l.listUnitPrice === null ? 0 : Math.max(0, l.listUnitPrice - l.agreedUnitPrice) * l.quantity), 0);
