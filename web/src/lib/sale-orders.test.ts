import { describe, expect, it } from "vitest";
import type { SaleLineDto } from "./api-types";
import { discountOf, groupLines, orderItemsSummary } from "./sale-orders";

const line = (lineNo: number, group: number, itemName: string, quantity: number, list: number | null, agreed: number, designName: string | null = "Shandar Bedroom Set"): SaleLineDto => ({
  id: String(lineNo), lineNo, group, designId: designName ? "d1" : null, designCode: designName ? "BD-210" : null, designName, itemName,
  materialName: designName ? "Teak" : null, colorName: null, colorHex: null, quantity, listUnitPrice: list, agreedUnitPrice: agreed, total: agreed * quantity, purchaseOrderNumber: null, purchaseOrderStatus: null, unitCost: null,
});

const lines = [
  line(1, 1, "Bed king", 1, 140_000, 130_000),
  line(2, 1, "Side table", 2, 15_000, 15_000),
  line(3, 2, "Mirror", 1, 8_000, 7_000, null),
];

describe("Sale Order lines", () => {
  it("groups each design's items together", () => {
    const groups = groupLines(lines);
    expect(groups.map((g) => g.title)).toEqual(["Shandar Bedroom Set", "Mirror"]);
    expect(groups[0].lines.map((l) => l.itemName)).toEqual(["Bed king", "Side table"]);
    expect(groups[0].total).toBe(160_000);
    expect(groups[0].options).toBe("Teak");
    expect(orderItemsSummary(lines)).toBe("Shandar Bedroom Set, Mirror");
  });

  it("adds up the discount from the catalogue price", () => {
    expect(discountOf(lines)).toBe(10_000 + 1_000);
    expect(discountOf(lines.map((l) => ({ ...l, listUnitPrice: null })))).toBe(0);
  });
});
