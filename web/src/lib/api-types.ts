/** Shapes returned by the SellEase API (see api/src/SellEase.Api). Money is in rupees. */

export type ApiRole = "Admin" | "Manager" | "Salesman";

export interface Me {
  id: string;
  userName: string;
  fullName: string;
  role: ApiRole;
  permissions: string[];
}

export interface CustomerDto {
  id: string;
  number: string;
  name: string;
  phone: string;
  address: string | null;
  note: string | null;
  isActive: boolean;
  version: number;
}

export interface FactoryDto {
  id: string;
  number: string;
  name: string;
  contactPerson: string | null;
  phone: string;
  city: string;
  speciality: string | null;
  isActive: boolean;
  version: number;
}

/** An item a category's designs can include, e.g. "Bed king" for Bedroom. */
export interface CategoryItemDto {
  id: string;
  name: string;
  sortOrder: number;
  isActive: boolean;
  version: number;
}

export interface CategoryDto {
  id: string;
  name: string;
  sortOrder: number;
  isActive: boolean;
  version: number;
  items: CategoryItemDto[];
}

export interface MaterialDto {
  id: string | null;
  name: string;
  /** Null for roles that may not see prices (Salesman). */
  surcharge: number | null;
}

export interface ColorDto {
  id: string | null;
  name: string;
  hex: string;
}

/** An item a design offers, with this design's price, and whether it is ticked at first. */
export interface DesignItemDto {
  id: string;
  categoryItemId: string;
  name: string;
  /** Null for roles that may not see prices (Salesman). */
  price: number | null;
  isDefault: boolean;
  /** False when the category item was switched off (only editors see these). */
  isActive: boolean;
}

/** Something sold without a design: mirror, lights, mattress. */
export interface OtherItemDto {
  id: string;
  name: string;
  /** Null for roles that may not see prices (Salesman). */
  price: number | null;
  sortOrder: number;
  isActive: boolean;
  version: number;
}

export interface PhotoDto {
  id: string;
  url: string;
}

export interface DesignDto {
  id: string;
  code: string;
  name: string;
  categoryId: string;
  description: string | null;
  materials: MaterialDto[];
  colors: ColorDto[];
  items: DesignItemDto[];
  isActive: boolean;
  version: number;
  photos: PhotoDto[];
}

export interface UserDto {
  id: string;
  userName: string;
  fullName: string;
  role: ApiRole;
  isActive: boolean;
}

export interface SettingsDto {
  businessName: string;
  currencyCode: string;
  currencySymbol: string;
  timeZone: string;
}

export interface AuditDto {
  id: string;
  at: string;
  userName: string | null;
  /** Added, Modified, Deleted, or a named action such as PasswordReset. */
  action: string;
  entityType: string;
  entityId: string;
  /** A readable name for the record, e.g. "CU-000012 Ahmed Raza". */
  label: string | null;
  /** JSON describing the change. */
  changes: string | null;
}

/** Where a Sale Order is in its journey (tracked apart from payment). */
export type SaleOrderStatus =
  | "confirmed" | "factoryOrdered" | "inProduction" | "received"
  | "readyForDelivery" | "delivered" | "closed" | "cancelled";

export type SalePaymentStatus = "unpaid" | "partial" | "paid" | "refunded";

export type PaymentMethod = "cash" | "bank" | "card";

/** One chosen item on a Sale Order, with the design and prices saved at the time of sale. */
export interface SaleLineDto {
  id: string;
  lineNo: number;
  /** Lines picked together from one design share a group. */
  group: number;
  designId: string | null;
  designCode: string | null;
  designName: string | null;
  itemName: string;
  materialName: string | null;
  colorName: string | null;
  colorHex: string | null;
  quantity: number;
  /** Catalogue price per piece; null for a Salesman. */
  listUnitPrice: number | null;
  agreedUnitPrice: number;
  total: number;
}

/** Money in (payment) or out (refund), or the reversal of a mistaken entry. Never deleted. */
export interface SalePaymentDto {
  id: string;
  number: string;
  kind: "payment" | "refund" | "reversal";
  method: PaymentMethod;
  amount: number;
  /** 1 = money in, -1 = money out. */
  direction: 1 | -1;
  at: string;
  takenBy: string;
  note: string | null;
  reversesPaymentId: string | null;
  isReversed: boolean;
}

export interface SaleOrderSummaryDto {
  id: string;
  number: string;
  customerName: string;
  customerPhone: string;
  orderDate: string;
  deliveryDate: string;
  salesmanName: string;
  status: SaleOrderStatus;
  paymentStatus: SalePaymentStatus;
  total: number;
  paid: number;
  balance: number;
  /** What was bought, e.g. "Shandar Bedroom Set, Mirror". */
  items: string;
}

export interface SaleOrderDto {
  id: string;
  number: string;
  customerId: string;
  customerNumber: string;
  customerName: string;
  customerPhone: string;
  customerAddress: string | null;
  orderDate: string;
  deliveryDate: string;
  salesmanId: string;
  salesmanName: string;
  note: string | null;
  status: SaleOrderStatus;
  paymentStatus: SalePaymentStatus;
  total: number;
  /** Catalogue total; null for a Salesman. */
  listTotal: number | null;
  paid: number;
  balance: number;
  cancelReason: string | null;
  cancelledAt: string | null;
  version: number;
  lines: SaleLineDto[];
  payments: SalePaymentDto[];
}
