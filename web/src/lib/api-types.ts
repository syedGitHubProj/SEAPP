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
  /** The Staff record this sign-in belongs to; null when it has none (e.g. the first Admin). */
  staffId: string | null;
}

export interface SettingsDto {
  businessName: string;
  currencyCode: string;
  currencySymbol: string;
  timeZone: string;
  /** Printed on customer invoices. */
  address: string | null;
  phone: string | null;
  invoiceFooter: string | null;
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
  /** The factory order this line is on (null if not ordered yet). */
  purchaseOrderNumber: string | null;
  purchaseOrderStatus: PurchaseOrderStatus | null;
  /** Factory cost per piece; null for a Salesman or before a Manager enters it. */
  unitCost: number | null;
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
  /** Factory cost of the lines ordered so far; null for a Salesman. */
  factoryCost: number | null;
  /** Total minus factory cost, once every line has a cost; otherwise null. */
  margin: number | null;
  /** The delivery under way or done (a cancelled one is left out). */
  deliveryNumber: string | null;
  deliveryStatus: DeliveryStatus | null;
  deliveryScheduledFor: string | null;
  deliveredAt: string | null;
}

export type PurchaseOrderStatus = "pendingApproval" | "rejected" | "ordered" | "inProduction" | "partlyReceived" | "received" | "cancelled";

/** One Sale Order line ordered from the factory. Costs are null for a Salesman. */
export interface PoLineDto {
  id: string;
  saleOrderLineId: string;
  saleOrderLineNo: number;
  designCode: string | null;
  designName: string | null;
  itemName: string;
  materialName: string | null;
  colorName: string | null;
  quantity: number;
  agreedUnitPrice: number;
  unitCost: number | null;
  totalCost: number | null;
  /** The goods receipt it arrived on (null while still at the factory). */
  receiptNumber: string | null;
}

/** A factory (purchase) order, placed against one Sale Order. */
export interface PurchaseOrderDto {
  id: string;
  number: string;
  saleOrderNumber: string;
  customerName: string;
  factoryId: string;
  factoryName: string;
  createdBy: string;
  createdById: string;
  orderDate: string;
  expectedDate: string;
  note: string | null;
  status: PurchaseOrderStatus;
  /** Ordered or in production, and past its expected date. */
  isLate: boolean;
  rejectReason: string | null;
  cancelReason: string | null;
  approvedBy: string | null;
  totalCost: number | null;
  sellingTotal: number;
  /** e.g. "Bed king, Side table ×2". */
  items: string;
  version: number;
  lines: PoLineDto[];
  /** The delivery date promised to the customer on the Sale Order. */
  promisedDelivery: string | null;
}

/** Someone who goes on deliveries. Workers don't sign in. */
export interface WorkerDto {
  id: string;
  number: string;
  name: string;
  phone: string;
  address: string | null;
  role: string;
  monthlySalary: number | null;
  joinedOn: string | null;
  isActive: boolean;
  version: number;
  /** Their app login, if any (e.g. a Salesman). */
  userId: string | null;
  userName: string | null;
  /** Commission on completed Sale Orders they took, as a % of the order total. */
  commissionPercent: number | null;
  /** Or a fixed commission per completed Sale Order. Never both. */
  commissionFixed: number | null;
  /** Commission earned and not yet paid. */
  commissionOwed: number;
  /** Whether their app login is switched on. */
  loginActive: boolean;
}

/** An app login a staff record can be linked to. */
export interface StaffLoginDto {
  id: string;
  userName: string;
  fullName: string;
  role: ApiRole;
  /** The staff record it is already linked to, if any. */
  staffId: string | null;
}

export interface CommissionDto {
  earned: number;
  paid: number;
  owed: number;
  /** Each order's commission; payments settle the oldest first, so `outstanding` is what is left on it. */
  orders: { saleOrderNumber: string; earnedOn: string; baseAmount: number; percent: number; amount: number; outstanding: number; isFixed: boolean }[];
  payments: { id: string; number: string; date: string; amount: number; method: PaymentMethod; note: string | null; paidBy: string; isReversed: boolean; reversedReason: string | null }[];
}

export interface ReceiptLineDto {
  id: string;
  purchaseOrderLineId: string;
  itemName: string;
  designName: string | null;
  quantity: number;
  condition: "good" | "damaged";
  note: string | null;
}

/** Goods that arrived from a factory against a factory order. */
export interface GoodsReceiptDto {
  id: string;
  number: string;
  purchaseOrderNumber: string;
  saleOrderNumber: string;
  factoryName: string;
  receivedOn: string;
  receivedBy: string;
  factoryInvoiceNo: string | null;
  note: string | null;
  invoicePhotoUrl: string | null;
  anyDamaged: boolean;
  lines: ReceiptLineDto[];
}

export type DeliveryStatus = "scheduled" | "delivered" | "cancelled";

export interface DeliveryDto {
  id: string;
  number: string;
  saleOrderNumber: string;
  customerName: string;
  customerPhone: string;
  address: string;
  scheduledFor: string;
  status: DeliveryStatus;
  note: string | null;
  team: { id: string; name: string; role: string; phone: string }[];
  items: string;
  balanceToCollect: number;
  deliveredAt: string | null;
  receivedBy: string | null;
  proofPhotoUrl: string | null;
  owingReason: string | null;
  cancelReason: string | null;
  version: number;
}

/** An expense category (an expense account). */
export interface ExpenseCategoryDto {
  id: string;
  code: string;
  name: string;
}

/** Money spent running the showroom (salaries included). Reversed, never deleted. */
export interface ExpenseDto {
  id: string;
  number: string;
  date: string;
  categoryId: string;
  category: string;
  description: string;
  amount: number;
  method: PaymentMethod;
  enteredBy: string;
  workerId: string | null;
  workerName: string | null;
  /** First day of the month a salary is for. */
  salaryMonth: string | null;
  isReversed: boolean;
  reversedReason: string | null;
  /** The Sale Order this is a direct cost of, if any. */
  saleOrderNumber: string | null;
}

export interface FactoryPaymentDto {
  id: string;
  number: string;
  date: string;
  factoryId: string;
  factoryName: string;
  purchaseOrderNumber: string | null;
  amount: number;
  method: PaymentMethod;
  note: string | null;
  paidBy: string;
  isReversed: boolean;
  reversedReason: string | null;
}

/** What each factory has been ordered, delivered to us, paid, and is still owed (below zero: paid in advance). */
export interface FactoryBalanceDto {
  factoryId: string;
  number: string;
  name: string;
  orderedCost: number;
  received: number;
  paid: number;
  owed: number;
}

export type MoneyAccountKey = "cash" | "bank" | "card";

export interface CashBookDto {
  date: string;
  isToday: boolean;
  accounts: { key: MoneyAccountKey; name: string; opening: number; in: number; out: number; closing: number }[];
  movements: { entryNumber: string; at: string; description: string; account: MoneyAccountKey; in: number; out: number; sourceType: string }[];
  closing: { id: string; date: string; bookCash: number; countedCash: number; difference: number; reason: string | null; closedBy: string; closedAt: string } | null;
}

export interface AmountRow {
  name: string;
  amount: number;
}

export interface ProfitLossDto {
  from: string;
  to: string;
  sales: number;
  costOfSales: number;
  grossProfit: number;
  grossMarginPct: number;
  expenses: AmountRow[];
  totalExpenses: number;
  netOperatingProfit: number;
  operatingMarginPct: number;
}

export interface BalanceSheetDto {
  date: string;
  assets: AmountRow[];
  totalAssets: number;
  liabilities: AmountRow[];
  totalLiabilities: number;
  equity: AmountRow[];
  totalEquity: number;
  balanced: boolean;
}

export interface SalesReportDto {
  from: string;
  to: string;
  orders: { number: string; orderDate: string; customer: string; salesman: string; status: SaleOrderStatus; total: number; paid: number; balance: number }[];
  ordersTotal: number;
  deliveredSales: number;
  collections: number;
}

export interface PurchasesReportDto {
  from: string;
  to: string;
  orders: { number: string; orderDate: string; factory: string; saleOrder: string; status: PurchaseOrderStatus; cost: number }[];
  orderedTotal: number;
  receivedValue: number;
  paidToFactories: number;
}

export interface ReceivablesDto {
  rows: { number: string; customer: string; phone: string; orderDate: string; status: SaleOrderStatus; delivered: boolean; total: number; paid: number; balance: number }[];
  total: number;
  dueNow: number;
}

export interface PayablesDto {
  rows: FactoryBalanceDto[];
  totalOwed: number;
  totalAdvances: number;
}

export interface OrderProfitDto {
  from: string;
  to: string;
  rows: { number: string; deliveredOn: string; customer: string; selling: number; factoryCost: number; directExpenses: number; profit: number; marginPct: number }[];
  selling: number;
  factoryCost: number;
  directExpenses: number;
  profit: number;
}

/** The dashboards' figures from the books. */
export interface ReportSummaryDto {
  salesThisWeek: number;
  collectionsThisWeek: number;
  netProfitThisMonth: number;
  receivables: number;
  payables: number;
  cashToday: number;
  /** Commission earned by salesmen and not yet paid. */
  commissionOwed: number;
}

/** A job role for staff without an app login, e.g. Loader, Driver. */
export interface StaffRoleDto {
  id: string;
  name: string;
  sortOrder: number;
  isActive: boolean;
  version: number;
}

/** Salesmen's commission for a period, and what each is owed now. */
export interface CommissionReportDto {
  from: string;
  to: string;
  rows: {
    staffId: string;
    name: string;
    percent: number | null;
    fixed: number | null;
    earnedInPeriod: number;
    paidInPeriod: number;
    owedNow: number;
    orders: { saleOrderNumber: string; earnedOn: string; orderTotal: number; percent: number; amount: number; outstanding: number; isFixed: boolean }[];
  }[];
  earnedInPeriod: number;
  paidInPeriod: number;
  owedNow: number;
}
