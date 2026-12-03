import { expect, test, type Page } from "@playwright/test";
import { completeOrder, devPassword, inDays, placeSaleOrder, randomPhone, signInByForm, staff, stateFile, tinyPng, unique } from "./helpers";

// Most tests run signed in as the salesman (see playwright.config.ts); others switch role below.

/** Types the same agreed price for every chosen item on a design (after the page has loaded). */
async function fillItemPrices(page: Page, price: string) {
  const boxes = page.getByLabel(/^Agreed price for /);
  await expect(boxes.first()).toBeVisible();
  for (const box of await boxes.all()) await box.fill(price);
}

test.describe("signing in", () => {
  test.use({ storageState: { cookies: [], origins: [] } });

  test("signed-out visitors are sent to sign-in, and a wrong password is refused", async ({ page }) => {
    await page.goto("/customers");
    await expect(page).toHaveURL(/\/sign-in\?next=%2Fcustomers/);
    // The business name comes from Settings, not from the code.
    const { businessName } = await (await page.request.get("/api/business-name")).json();
    expect(businessName).toBeTruthy();
    await expect(page.getByText(businessName, { exact: true })).toBeVisible();
    await signInByForm(page, "nobody-here", "wrong-password");
    await expect(page.getByText("That username or password is not right.")).toBeVisible();
  });

  test("a salesman signs in with a phone number typed with a dash, and signs out", async ({ page }) => {
    await page.goto("/catalog");
    await page.getByLabel("Username or phone number").fill("0300-1234567");
    await page.getByLabel("Password").fill(devPassword());
    await page.getByRole("button", { name: "Sign in" }).click();
    await expect(page).toHaveURL(/\/catalog$/);
    await expect(page.getByRole("heading", { name: "Furniture catalogue", level: 1 })).toBeVisible();

    await page.getByRole("button", { name: "Sign out" }).first().click();
    await expect(page).toHaveURL(/\/sign-in/);
  });
});

test("salesman takes a Sale Order with an agreed price per item and an advance, then the balance", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("heading", { name: /Bilal/ })).toBeVisible();

  // Sale Order: design and items. A salesman sees no catalogue prices and types a price per piece for each item.
  await page.goto("/catalog");
  await page.getByRole("link", { name: "Select Royal Sofa Set" }).click();
  await expect(page.getByRole("heading", { name: "Royal Sofa Set" })).toBeVisible();
  await expect(page.getByRole("checkbox", { name: "3 seater sofa" })).toBeChecked();
  await expect(page.getByRole("checkbox", { name: "Centre table" })).not.toBeChecked();
  await page.getByRole("checkbox", { name: "Centre table" }).check();
  await page.getByRole("checkbox", { name: "Side table" }).check();
  await page.getByRole("button", { name: "More: Side table" }).click();
  await expect(page.getByLabel("How many: Side table")).toHaveText("2");
  await expect(page.getByText("6 items chosen")).toBeVisible();
  await expect(page.getByText("Catalogue price")).toHaveCount(0);
  await expect(page.getByText("Rs.")).toHaveText(["Rs. 0"]);
  const prices = page.getByLabel(/^Agreed price for /);
  await expect(prices).toHaveCount(5);
  await expect(prices.first()).toHaveValue("");
  const add = page.getByRole("button", { name: "Add to Sale Order" });
  for (const box of await prices.all()) {
    await expect(add).toBeDisabled();
    await box.fill("20000");
  }
  await expect(page.getByText("Rs. 120,000")).toBeVisible(); // 6 pieces × 20,000
  await expect(page.getByText("Discount from catalogue")).toHaveCount(0);
  await add.click();

  await expect(page).toHaveURL(/\/orders\/new$/);
  await expect(page.getByText("Side table ×2").first()).toBeVisible();
  const next = page.getByRole("button", { name: "Save & receive advance" });
  await expect(next).toBeDisabled();
  // Part of the number finds nobody; the full number, typed any way, finds the customer.
  const phone = page.getByLabel(/Customer's phone number/);
  await phone.fill("4567890");
  await page.getByRole("button", { name: "Find" }).click();
  await expect(page.getByText("No customer has this number.")).toBeVisible();
  await phone.fill("+92 321 4567890");
  await page.getByRole("button", { name: "Find" }).click();
  await page.getByRole("list", { name: "Customer with this number" }).getByRole("button", { name: /Mr\. Imran Khan/ }).click();
  await expect(page.getByRole("button", { name: "Change" })).toBeVisible();
  await page.getByLabel(/Expected delivery/).fill(inDays(21));
  await next.click();

  await expect(page.getByRole("heading", { name: "Save Sale Order" })).toBeVisible();
  await page.getByLabel(/Advance amount/).fill("80,000");
  await expect(page.locator("dl").getByText("Rs. 40,000")).toBeVisible(); // balance
  await page.getByRole("button", { name: "Card" }).click();
  await page.getByRole("button", { name: "Save and record advance" }).click();

  await expect(page.getByRole("heading", { name: "Sale Order created successfully!" })).toBeVisible();
  const number = (await page.getByText(/^SO-\d{6}$/).textContent())!;
  await expect(page.getByRole("link", { name: "Create factory order" })).toBeVisible();

  // The Sale Order is saved: items grouped under the design, the advance listed, no catalogue prices.
  await page.getByRole("link", { name: "View Sale Order" }).click();
  await expect(page.getByRole("heading", { name: `Sale Order ${number}` })).toBeVisible();
  const items = page.getByRole("region", { name: "Items sold" });
  await expect(items.getByRole("heading", { name: "Royal Sofa Set" })).toBeVisible();
  await expect(items.getByText("Side table")).toBeVisible();
  const payments = page.getByRole("region", { name: "Payments" });
  await expect(payments.getByText(/RC-\d{6} · Payment/)).toBeVisible();
  await expect(payments.getByText(/Card · Bilal \(Salesman\)/)).toBeVisible();
  await expect(page.getByText("Part paid").first()).toBeVisible();
  await expect(page.getByRole("button", { name: "Give refund" })).toHaveCount(0);
  await expect(page.getByRole("button", { name: "Cancel Sale Order" })).toHaveCount(0);

  // The balance is taken later; more than the balance is refused.
  await page.getByRole("button", { name: "Take payment" }).click();
  const form = page.getByRole("region", { name: "Take a payment" });
  await form.getByLabel(/^Amount/).fill("40001");
  await expect(form.getByText("That's more than the balance.")).toBeVisible();
  await form.getByLabel(/^Amount/).fill("40000");
  await form.getByRole("button", { name: "Bank transfer" }).click();
  await form.getByRole("button", { name: "Save" }).click();
  await expect(page.getByText("Paid", { exact: true }).first()).toBeVisible();
  await expect(page.getByRole("button", { name: "Take payment" })).toHaveCount(0);

  await page.goto("/orders");
  await expect(page.getByRole("heading", { name: "My Sale Orders" })).toBeVisible();
  await expect(page.getByRole("link", { name: number }).filter({ visible: true })).toBeVisible();
});

test.describe("as manager, a Sale Order", () => {
  test.use({ storageState: stateFile("manager") });

  test("is cancelled with a reason, its advance refunded, and a mistaken payment reversed", async ({ page }) => {
    const number = await placeSaleOrder(page.request);

    await page.goto(`/orders/view?number=${number}`);
    await expect(page.getByRole("heading", { name: `Sale Order ${number}` })).toBeVisible();

    // A second payment typed by mistake is reversed: it stays on record, marked "Reversed".
    await page.getByRole("button", { name: "Take payment" }).click();
    await page.getByRole("region", { name: "Take a payment" }).getByLabel(/^Amount/).fill("5000");
    await page.getByRole("region", { name: "Take a payment" }).getByRole("button", { name: "Save" }).click();
    const payments = page.getByRole("region", { name: "Payments" });
    await expect(payments.getByText(/· Payment/)).toHaveCount(2);
    await payments.getByRole("button", { name: /^Reverse RC-/ }).last().click();
    const reverse = page.getByRole("region", { name: /^Reverse RC-/ });
    await reverse.getByLabel(/^Reason/).fill("Typed twice");
    await reverse.getByRole("button", { name: "Reverse" }).click();
    await expect(payments.getByText("Reversed")).toBeVisible();
    await expect(payments.getByText(/· Reversal/)).toBeVisible();

    await page.getByRole("button", { name: "Cancel Sale Order" }).click();
    const cancel = page.getByRole("region", { name: "Cancel this Sale Order" });
    await expect(cancel.getByRole("button", { name: "Cancel Sale Order" })).toBeDisabled();
    await cancel.getByLabel(/^Reason/).fill("Customer changed their mind");
    await cancel.getByRole("button", { name: "Cancel Sale Order" }).click();
    await expect(page.getByText("Cancelled: Customer changed their mind")).toBeVisible();
    await expect(page.getByRole("button", { name: "Take payment" })).toHaveCount(0);

    await page.getByRole("button", { name: "Give refund" }).click();
    const refund = page.getByRole("region", { name: "Give money back" });
    await refund.getByLabel(/^Amount/).fill("15000");
    await expect(refund.getByRole("button", { name: "Save" })).toBeDisabled(); // a reason is needed
    await refund.getByLabel(/^Reason/).fill("Advance returned in cash");
    await refund.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Refunded", { exact: true }).first()).toBeVisible();
    await expect(payments.getByText(/· Refund/)).toBeVisible();
  });

  test("is split across two factories with costs, and shows its margin", async ({ page }) => {
    const number = await placeSaleOrder(page.request, 10_000); // sold for 40,000 + 2 × 7,000 = 54,000
    await page.goto(`/orders/view?number=${number}`);
    await expect(page.getByText("Not ordered yet")).toHaveCount(2);
    await page.getByRole("link", { name: "Create factory order" }).click();

    await expect(page.getByRole("heading", { name: "New factory order" })).toBeVisible();
    await expect(page.getByRole("combobox", { name: /For Sale Order/ })).toHaveValue(number);
    await page.getByRole("checkbox", { name: /Side table/ }).uncheck(); // the side tables go to another factory
    await page.getByLabel("Factory cost per piece for Coffee table").fill("25000");
    await page.getByRole("combobox", { name: /^Factory/ }).selectOption({ label: "Chiniot Royal Works — Chiniot" });
    await page.getByLabel(/Expected completion/).fill(inDays(20));
    await expect(page.locator("dl").getByText("Rs. 15,000")).toBeVisible(); // margin on the coffee table
    await page.getByRole("button", { name: "Create factory order" }).click();
    await expect(page.getByRole("heading", { name: /^Factory order PO-\d{6}$/ })).toBeVisible();
    await expect(page.getByText("Ordered", { exact: true }).first()).toBeVisible();

    await page.goto(`/factory-orders/new?so=${number}`);
    await expect(page.getByRole("checkbox", { name: /Coffee table/ })).toHaveCount(0); // already ordered
    await page.getByLabel("Factory cost per piece for Side table").fill("4000");
    await page.getByRole("combobox", { name: /^Factory/ }).selectOption({ label: "Lahore Woodcraft — Lahore" });
    // A date in the past turns the box red with a message, and the order can't be created.
    const expected = page.getByLabel(/Expected completion/);
    await expected.fill(inDays(-3));
    await expect(expected).toHaveAttribute("aria-invalid", "true");
    await expect(page.getByText("This date can't be in the past.", { exact: false })).toBeVisible();
    await expect(page.getByRole("button", { name: "Create factory order" })).toBeDisabled();
    await expected.fill(inDays(25));
    await expect(expected).not.toHaveAttribute("aria-invalid");
    // The customer was promised delivery in 30 days: a later factory date warns but is still allowed.
    await expected.fill(inDays(40));
    await expect(page.getByText(/This is after the delivery date promised to the customer/)).toBeVisible();
    await expect(page.getByRole("button", { name: "Create factory order" })).toBeEnabled();
    await expected.fill(inDays(25));
    await expect(page.getByText(/This is after the delivery date promised to the customer/)).toHaveCount(0);
    await page.getByRole("button", { name: "Create factory order" }).click();
    await expect(page.getByRole("heading", { name: /^Factory order PO-\d{6}$/ })).toBeVisible();

    await page.goto(`/orders/view?number=${number}`);
    await expect(page.getByText("Not ordered yet")).toHaveCount(0);
    await expect(page.getByText("Factory ordered").first()).toBeVisible();
    await expect(page.getByRole("link", { name: "Create factory order" })).toHaveCount(0);
    await expect(page.getByText("Rs. 21,000")).toBeVisible(); // 54,000 - 25,000 - 2 × 4,000
  });

});

test("a salesman's factory order has no cost, is rejected with a reason, resent, and approved by a manager", async ({ page, browser }) => {
  const number = await placeSaleOrder(page.request);
  await page.goto(`/factory-orders/new?so=${number}`);
  await expect(page.getByLabel(/Factory cost per piece/)).toHaveCount(0);
  await expect(page.getByText("A Manager will check this factory order")).toBeVisible();
  await page.getByRole("combobox", { name: /^Factory/ }).selectOption({ label: "Lahore Woodcraft — Lahore" });
  await page.getByLabel(/Expected completion/).fill(inDays(20));
  await page.getByRole("button", { name: "Send for approval" }).click();
  await expect(page.getByRole("heading", { name: /^Factory order PO-\d{6}$/ })).toBeVisible();
  const po = (await page.getByRole("heading", { name: /^Factory order / }).textContent())!.replace("Factory order ", "");
  await expect(page.getByText("Waiting for a Manager to approve it")).toBeVisible();
  await expect(page.getByRole("button", { name: "Approve" })).toHaveCount(0);

  // The manager sends it back with a reason.
  const manager = await browser.newContext({ storageState: stateFile("manager") });
  const mp = await manager.newPage();
  await mp.goto(`/factory-orders/view?number=${po}`);
  await mp.getByRole("button", { name: "Reject" }).click();
  await mp.getByRole("region", { name: "Send back to the Salesman" }).getByLabel(/^Reason/).fill("Chiniot makes these tables");
  await mp.getByRole("region", { name: "Send back to the Salesman" }).getByRole("button", { name: "Reject" }).click();
  await expect(mp.getByText("Rejected: Chiniot makes these tables")).toBeVisible();

  // The salesman sees the reason, changes the factory and sends it again.
  await page.reload();
  await expect(page.getByText("Rejected: Chiniot makes these tables")).toBeVisible();
  await page.getByRole("button", { name: "Change" }).click();
  const edit = page.getByRole("region", { name: "Change factory order" });
  await edit.getByRole("combobox", { name: /^Factory/ }).selectOption({ label: "Chiniot Royal Works — Chiniot" });
  await edit.getByRole("button", { name: "Send again" }).click();
  await expect(page.getByText("Waiting for a Manager to approve it")).toBeVisible();

  // The manager finds it waiting, enters the costs and approves.
  await mp.goto("/factory-orders");
  await mp.getByRole("button", { name: "Waiting for approval" }).first().click();
  await mp.getByRole("link", { name: po }).filter({ visible: true }).click();
  await mp.getByRole("button", { name: "Approve" }).click();
  const approve = mp.getByRole("region", { name: "Approve and enter the factory cost" });
  await approve.getByLabel("Factory cost per piece for Coffee table").fill("25000");
  await expect(approve.getByRole("button", { name: "Approve" })).toBeDisabled(); // every item needs a cost
  await approve.getByLabel("Factory cost per piece for Side table").fill("4000");
  await expect(approve.getByText("Rs. 33,000")).toBeVisible();
  await approve.getByRole("button", { name: "Approve" }).click();
  await expect(mp.getByText("Approved by Imran (Manager)")).toBeVisible();
  await mp.getByRole("button", { name: "Mark in production" }).click();
  await expect(mp.getByText("In production").first()).toBeVisible();
  await manager.close();

  // The salesman sees it approved, with no costs.
  await page.reload();
  await expect(page.getByText("In production").first()).toBeVisible();
  await expect(page.getByText("Factory cost")).toHaveCount(0);
  await page.goto(`/orders/view?number=${number}`);
  await expect(page.getByText("In production").first()).toBeVisible();
  await expect(page.getByText(/^cost /)).toHaveCount(0);
});

test("a customer not found by phone is added during the Sale Order, and found next time", async ({ page }) => {
  const name = unique("Walk-in");
  const number = randomPhone();
  await page.goto("/catalog/LV-402");
  await fillItemPrices(page, "42000");
  await page.getByRole("button", { name: "Add to Sale Order" }).click();
  await page.getByLabel(/Customer's phone number/).fill(number);
  await page.getByRole("button", { name: "Find" }).click();
  await page.getByRole("button", { name: "Add as new customer" }).click();
  await expect(page.getByLabel(/^Phone/)).toHaveValue(number);
  await page.getByLabel(/Customer name/).fill(name);
  await page.getByLabel(/Expected delivery/).fill(inDays(14));
  await page.getByRole("button", { name: "Save & receive advance" }).click();

  await page.getByLabel(/Advance amount/).fill("999999999");
  await expect(page.getByText("can't be more than the Sale Order total")).toBeVisible();
  await expect(page.getByRole("button", { name: "Save and record advance" })).toBeDisabled();
  // No advance is required.
  await page.getByLabel(/Advance amount/).fill("");
  await page.getByRole("button", { name: "Save without advance" }).click();
  await expect(page.getByRole("heading", { name: "Sale Order created successfully!" })).toBeVisible();
  await expect(page.getByText(name)).toBeVisible();

  await page.goto("/catalog/LV-402");
  await fillItemPrices(page, "42000");
  await page.getByRole("button", { name: "Add to Sale Order" }).click();
  await page.getByLabel(/Customer's phone number/).fill(number.replace("-", " "));
  await page.getByRole("button", { name: "Find" }).click();
  await expect(page.getByRole("list", { name: "Customer with this number" }).getByRole("button", { name: new RegExp(name) })).toHaveCount(1);
});

test("salesman adds an other item (a mirror) to the Sale Order without seeing its price", async ({ page }) => {
  await page.goto("/catalog");
  await page.getByRole("button", { name: /^Other items/ }).click();
  await page.getByRole("link", { name: "Select Mirror" }).click();
  await expect(page.getByRole("heading", { name: "Mirror" })).toBeVisible();
  await expect(page.getByText("Catalogue price")).toHaveCount(0);
  await page.getByRole("button", { name: "Increase quantity" }).click();
  await page.getByLabel(/Agreed selling price/).fill("7000");
  await expect(page.getByText("Rs. 14,000")).toBeVisible();
  await page.getByRole("button", { name: "Add to Sale Order" }).click();
  await expect(page).toHaveURL(/\/orders\/new$/);
  await expect(page.getByText("Mirror", { exact: true }).first()).toBeVisible();
  await expect(page.getByText("Rs. 14,000").first()).toBeVisible();

  // Saved as a Sale Order line of its own.
  await page.getByLabel(/Customer's phone number/).fill("0321-4567890");
  await page.getByRole("button", { name: "Find" }).click();
  await page.getByRole("list", { name: "Customer with this number" }).getByRole("button", { name: /Mr\. Imran Khan/ }).click();
  await page.getByLabel(/Expected delivery/).fill(inDays(7));
  await page.getByRole("button", { name: "Save & receive advance" }).click();
  await page.getByRole("button", { name: "Save without advance" }).click();
  await page.getByRole("link", { name: "View Sale Order" }).click();
  await expect(page.getByRole("region", { name: "Items sold" }).getByRole("heading", { name: "Mirror" })).toBeVisible();
  await expect(page.getByText("Unpaid").first()).toBeVisible();
});

test("on a design, the salesman also adds an other item (mirror) to the same Sale Order without changing the design", async ({ page }) => {
  await page.goto("/catalog/LV-402");
  await expect(page.getByRole("heading", { name: "Coffee Table Set" })).toBeVisible();
  await fillItemPrices(page, "20000"); // coffee table and side table, ticked by default
  const others = page.getByRole("group", { name: "Other items (not part of this design)" });
  await others.getByRole("checkbox", { name: "Mirror", exact: true }).check();
  await others.getByRole("button", { name: "More: Mirror" }).click();
  const add = page.getByRole("button", { name: "Add to Sale Order" });
  await expect(add).toBeDisabled(); // the mirror's agreed price is still empty
  await others.getByLabel("Agreed price for Mirror").fill("7000");
  await expect(page.getByText("4 items chosen")).toBeVisible();
  await expect(page.getByText("Rs. 54,000")).toBeVisible(); // 20,000 + 20,000 + 2 × 7,000
  await add.click();

  await expect(page).toHaveURL(/\/orders\/new$/);
  await expect(page.getByText("Coffee Table Set").first()).toBeVisible();
  await expect(page.getByText("Mirror", { exact: true }).first()).toBeVisible();
  await expect(page.getByText("Rs. 14,000").first()).toBeVisible();

  // The design itself still offers only its own items.
  const design = await (await page.request.get("/api/catalog/designs/LV-402")).json();
  expect(design.items.map((i: { name: string }) => i.name)).not.toContain("Mirror");
});

test("salesman has no customer list", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("link", { name: "Customers" })).toHaveCount(0);
  await page.goto("/customers");
  await expect(page.getByText("Your role isn't allowed to do this.")).toBeVisible();
  expect((await page.request.get("/api/customers")).status()).toBe(403);
});

test("salesman can't add designs or manage factories", async ({ page }) => {
  await page.goto("/catalog");
  await expect(page.getByRole("link", { name: "Select Royal Sofa Set" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Add design" })).toHaveCount(0);
  await expect(page.getByRole("link", { name: /^Edit design/ })).toHaveCount(0);
  await expect(page.getByRole("link", { name: "Factories" })).toHaveCount(0);
  await page.goto("/factories");
  await expect(page.getByText("Only Managers and Admin can manage factories.")).toBeVisible();
});

test.describe("as manager", () => {
  test.use({ storageState: stateFile("manager") });

  test("sees the dashboard and finance pages", async ({ page }) => {
    await page.goto("/");
    await expect(page.getByRole("heading", { name: "Showroom manager" })).toBeVisible();
    await page.getByRole("link", { name: /Commission owed to salesmen/ }).click();
    await expect(page.getByRole("button", { name: "Commission", exact: true })).toHaveAttribute("aria-pressed", "true");
    await page.goto("/finance/cash-book");
    await expect(page.getByTestId("closing-cash")).toContainText("Rs.");
    await page.goto("/reports/profit-loss");
    await expect(page.getByTestId("net-profit")).toContainText("Rs.");
  });

  test("edits customers but cannot add one from the customer list", async ({ page }) => {
    const name = unique("Aa Test Buyer");
    const created = await page.request.post("/api/customers", { data: { name, phone: randomPhone() } });
    expect(created.ok()).toBeTruthy();

    await page.goto("/customers");
    await expect(page.getByRole("heading", { name: "Customers", level: 1 })).toBeVisible();
    await expect(page.getByRole("button", { name: /Add customer/ })).toHaveCount(0);
    await page.getByRole("searchbox", { name: "Search", exact: true }).fill(name);
    await expect(page.getByText(/CU-\d{6}/).filter({ visible: true }).first()).toBeVisible();
    await page.getByRole("button", { name: `Edit ${name}` }).filter({ visible: true }).click();
    await page.getByLabel(/^Phone/).fill("12");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Enter a full phone number")).toBeVisible();
    await page.getByLabel(/^Phone/).fill(randomPhone());
    await page.getByLabel(/^Address/).fill("Gulberg III");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Gulberg III").filter({ visible: true })).toBeVisible();
  });

  test("a switched-off customer is not found on new Sale Orders until switched on", async ({ page }) => {
    const name = unique("Aa Leaver");
    const number = randomPhone();
    const created = await page.request.post("/api/customers", { data: { name, phone: number } });
    expect(created.ok()).toBeTruthy();

    await page.goto("/customers");
    await page.getByRole("searchbox", { name: "Search", exact: true }).fill(name);
    // Wait until the search has narrowed the list to this one customer.
    await expect(page.getByRole("button", { name: /^Switch off: / }).filter({ visible: true })).toHaveCount(1);
    page.once("dialog", (d) => void d.accept());
    await page.getByRole("button", { name: `Switch off: ${name}` }).filter({ visible: true }).click();
    await expect(page.getByText("No customers found.").filter({ visible: true })).toBeVisible();

    await page.goto("/catalog/LV-402");
    await page.getByRole("button", { name: "Add to Sale Order" }).click();
    await page.getByLabel(/Customer's phone number/).fill(number);
    await page.getByRole("button", { name: "Find" }).click();
    await expect(page.getByText("No customer has this number.")).toBeVisible();

    await page.goto("/customers");
    await page.getByRole("searchbox", { name: "Search", exact: true }).fill(name);
    await page.getByLabel("Show switched-off records").check();
    await page.getByRole("button", { name: `Switch on: ${name}` }).filter({ visible: true }).click();
    await page.getByLabel("Show switched-off records").uncheck();
    await expect(page.getByRole("button", { name: `Switch off: ${name}` }).filter({ visible: true })).toBeVisible();
  });

  test("adds a factory and can order from it", async ({ page }) => {
    const name = unique("Sialkot Wood");
    await page.goto("/factories");
    await page.getByRole("button", { name: "Add factory" }).click();
    await page.getByLabel(/^Factory name/).fill(name);
    await page.getByLabel(/^Phone/).fill(randomPhone());
    await page.getByLabel(/^City/).fill("Sialkot");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText(name).filter({ visible: true })).toBeVisible();

    const number = await placeSaleOrder(page.request, 0);
    await page.goto(`/factory-orders/new?so=${number}`);
    await page.getByRole("combobox", { name: /^Factory/ }).selectOption({ label: `${name} — Sialkot` });

    // Switched off, it is no longer offered for new factory orders.
    await page.goto("/factories");
    page.once("dialog", (d) => void d.accept());
    await page.getByRole("button", { name: `Switch off: ${name}` }).filter({ visible: true }).click();
    await expect(page.getByText(name).filter({ visible: true })).toHaveCount(0);
    await page.goto(`/factory-orders/new?so=${number}`);
    await expect(page.getByRole("combobox", { name: /^Factory/ }).getByRole("option", { name: new RegExp(name) })).toHaveCount(0);
  });

  test("adds, renames and switches off a catalogue category", async ({ page }) => {
    const name = unique("Outdoor");
    await page.goto("/catalog");
    await page.getByRole("link", { name: "Categories" }).click();
    await expect(page.getByRole("heading", { name: "Catalogue categories", level: 1 })).toBeVisible();
    await page.getByRole("button", { name: "Add category" }).click();
    await page.getByLabel(/^Name/).fill(name);
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText(name).filter({ visible: true })).toBeVisible();

    await page.getByRole("button", { name: `Edit ${name}` }).filter({ visible: true }).click();
    await page.getByLabel(/^Name/).fill(`${name} Garden`);
    await page.getByRole("button", { name: "Save" }).click();
    await page.goto("/catalog");
    await expect(page.getByRole("button", { name: new RegExp(`${name} Garden`) })).toBeVisible();

    await page.goto("/catalog/categories");
    page.once("dialog", (d) => void d.accept());
    await page.getByRole("button", { name: `Switch off: ${name} Garden` }).filter({ visible: true }).click();
    await expect(page.getByRole("button", { name: `Switch on: ${name} Garden` }).filter({ visible: true })).toBeVisible();
    await page.goto("/catalog");
    await expect(page.getByRole("heading", { name: "Furniture catalogue" })).toBeVisible();
    await expect(page.getByRole("button", { name: new RegExp(`${name} Garden`) })).toHaveCount(0);
  });

  test("adds a design with items, options and a photo, and a salesman can sell it", async ({ page, browser }) => {
    const code = `T-${Date.now().toString().slice(-6)}`;
    const chair = unique("Lounge chair");
    const cushion = unique("Cushion");

    // The Living category's item list gets two new items.
    await page.goto("/catalog/categories");
    await page.getByRole("button", { name: "Items for Living" }).filter({ visible: true }).click();
    const items = page.getByRole("region", { name: "Items for Living" });
    for (const name of [chair, cushion]) {
      await items.getByRole("button", { name: "Add item" }).click();
      await page.getByLabel(/^Item name/).fill(name);
      await page.getByRole("button", { name: "Save" }).click();
      await expect(items.getByText(name)).toBeVisible();
    }

    await page.goto("/catalog");
    await page.getByRole("link", { name: "Add design" }).click();
    await expect(page.getByLabel(/^Base price/)).toHaveCount(0);
    await expect(page.getByLabel(/^Dimensions/)).toHaveCount(0);
    await page.getByLabel(/^Design code/).fill(code);
    await page.getByLabel(/^Design name/).fill(`Test Chair ${code}`);
    await page.getByLabel(/^Category/).selectOption({ label: "Living" });
    await page.getByRole("checkbox", { name: chair, exact: true }).check();
    await page.getByLabel(`Price for ${chair}`).fill("50000");
    await page.getByLabel(`Ticked by default: ${chair}`).check();
    await page.getByRole("checkbox", { name: cushion, exact: true }).check();
    await page.getByLabel(`Price for ${cushion}`).fill("2000");
    await expect(page.getByText("Rs. 50,000")).toBeVisible(); // price of the items ticked by default
    await page.getByRole("button", { name: "Add material" }).click();
    await page.getByRole("textbox", { name: "Material" }).fill("Leather");
    await page.getByRole("textbox", { name: "Extra charge" }).fill("5000");
    await page.getByRole("button", { name: "Save design" }).click();

    // Saved: the editor reopens for the new design so photos can be added.
    await expect(page.getByRole("heading", { name: `Edit ${code}` })).toBeVisible();
    await page.locator('input[type="file"]').setInputFiles({ name: "chair.png", mimeType: "image/png", buffer: tinyPng });
    await expect(page.getByAltText("Main photo")).toBeVisible();

    // The manager sees the catalogue price of the chosen items.
    await page.goto(`/catalog/${code}`);
    await expect(page.getByRole("checkbox", { name: chair })).toBeChecked();
    await page.getByRole("checkbox", { name: cushion }).check();
    await page.getByRole("button", { name: `More: ${cushion}` }).click();
    // Catalogue price per piece; the leather charge is on the first item.
    await expect(page.getByLabel(`Agreed price for ${chair}`)).toHaveValue("55000");
    await expect(page.getByLabel(`Agreed price for ${cushion}`)).toHaveValue("2000");
    await expect(page.getByText("Rs. 59,000").first()).toBeVisible(); // 55,000 + 2 × 2,000
    await page.getByLabel(`Agreed price for ${chair}`).fill("50000");
    await expect(page.getByText("Discount from catalogue: Rs. 5,000")).toBeVisible();

    // A salesman sees it with its photo, but no prices.
    const salesman = await browser.newContext({ storageState: stateFile("salesman") });
    const sp = await salesman.newPage();
    await sp.goto(`/catalog/${code}`);
    await expect(sp.getByRole("heading", { name: `Test Chair ${code}` })).toBeVisible();
    await expect(sp.getByRole("img", { name: `Test Chair ${code}` }).first()).toBeVisible();
    await expect(sp.getByRole("checkbox", { name: chair })).toBeChecked();
    await sp.getByRole("checkbox", { name: cushion }).check();
    await expect(sp.getByLabel(`Agreed price for ${cushion}`)).toHaveValue("");
    await expect(sp.getByText("Catalogue price")).toHaveCount(0);
    await expect(sp.getByText("Rs.")).toHaveText(["Rs. 0"]);
    await salesman.close();
  });

  test("a duplicate design code is refused with a clear message", async ({ page }) => {
    await page.goto("/catalog/edit");
    await page.getByLabel(/^Design code/).fill("SF-310");
    await page.getByLabel(/^Design name/).fill("Copy");
    await page.getByLabel(/^Category/).selectOption({ label: "Sofa" });
    await page.getByRole("button", { name: "Save design" }).click();
    await expect(page.getByText("Please check the highlighted fields.")).toBeVisible(); // no items yet
    await page.getByRole("checkbox", { name: "3 seater sofa", exact: true }).check();
    await page.getByLabel("Price for 3 seater sofa").fill("1000");
    await page.getByRole("button", { name: "Save design" }).click();
    await expect(page.getByText("That name or code is already used.")).toBeVisible();
  });

  test("adds, prices and switches off an other item", async ({ page }) => {
    const name = unique("Wall clock");
    await page.goto("/catalog");
    await page.getByRole("link", { name: "Other items" }).click();
    await expect(page.getByRole("heading", { name: "Other items", level: 1 })).toBeVisible();
    await page.getByRole("button", { name: "Add item" }).click();
    await page.getByLabel(/^Name/).fill(name);
    await page.getByLabel(/^Price/).fill("4,500");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText(name).filter({ visible: true })).toBeVisible();
    await expect(page.getByText("Rs. 4,500").filter({ visible: true }).first()).toBeVisible();

    page.once("dialog", (d) => void d.accept());
    await page.getByRole("button", { name: `Switch off: ${name}` }).filter({ visible: true }).click();
    await expect(page.getByRole("button", { name: `Switch on: ${name}` }).filter({ visible: true })).toBeVisible();
    await page.goto("/catalog");
    await page.getByRole("button", { name: /^Other items/ }).click();
    await expect(page.getByRole("link", { name: "Select Mirror" })).toBeVisible();
    await expect(page.getByRole("link", { name: `Select ${name}` })).toHaveCount(0);
  });

  test("can't open staff accounts, settings or the audit log", async ({ page }) => {
    for (const path of ["/admin/settings", "/admin/audit"]) {
      await page.goto(path);
      await expect(page.getByText("Your role isn't allowed to do this.")).toBeVisible();
    }
  });
});

test.describe("as manager, receiving and delivery", () => {
  test.use({ storageState: stateFile("manager") });

  test("goods arrive in two parts, then the order is delivered by a team and closed when the balance is collected", async ({ page }) => {
    // A worker for the delivery team.
    const worker = unique("Rashid");
    await page.goto("/workers");
    await page.getByRole("button", { name: "Add staff member" }).click();
    await page.getByLabel(/^Name/).fill(worker);
    await page.getByLabel(/^Phone/).fill(randomPhone());
    await page.getByLabel(/^Role/).selectOption("Salesman");
    // A Manager sees the app login but only an Admin can change it.
    await expect(page.getByText("Only an Admin can change app logins.")).toBeVisible();
    await page.getByLabel(/^Monthly salary/).fill("30,000");
    await page.getByLabel(/^Date of joining/).fill("2025-03-01");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText(worker).filter({ visible: true })).toBeVisible();
    await expect(page.getByText("Rs. 30,000").filter({ visible: true }).first()).toBeVisible();

    // A Sale Order (54,000, 10,000 paid) on an approved factory order.
    const number = await placeSaleOrder(page.request, 10_000);
    const so = await (await page.request.get(`/api/sale-orders/${number}`)).json();
    const factories = await (await page.request.get("/api/factories")).json();
    const created = await page.request.post("/api/purchase-orders", {
      data: {
        saleOrderNumber: number,
        factoryId: factories[0].id,
        expectedDate: inDays(10),
        lines: so.lines.map((l: { id: string }) => ({ saleOrderLineId: l.id, unitCost: 5000 })),
      },
    });
    expect(created.ok()).toBeTruthy();
    const po = (await created.json()).number as string;

    // First the coffee table arrives.
    await page.goto("/receiving");
    await page.getByRole("link", { name: `Receive ${po}` }).click();
    await expect(page.getByRole("heading", { name: "Receive goods" })).toBeVisible();
    await page.getByRole("checkbox", { name: "Arrived: Side table" }).uncheck();
    await page.getByLabel("Factory invoice no.").fill("CRW-0457");
    // The invoice photo is optional: this first receipt is saved without one.
    await expect(page.getByText("Photo of the factory invoice (optional)")).toBeVisible();
    await page.getByRole("button", { name: "Save receipt" }).click();
    await expect(page.getByRole("heading", { name: "Receiving", level: 1 })).toBeVisible();

    // Then the side tables, one damaged, with a photo of the invoice.
    await page.getByRole("link", { name: `Receive ${po}` }).click();
    await expect(page.getByText(/Coffee table × 1 — Received on GR-\d{6}/)).toBeVisible();
    await page.getByLabel("Condition of Side table").selectOption("damaged");
    const save = page.getByRole("button", { name: "Save receipt" });
    await expect(save).toBeDisabled(); // a damaged item needs a note
    await page.getByLabel("Note for Side table").fill("One leg scratched");
    await page.locator('input[type="file"]').setInputFiles({ name: "invoice.png", mimeType: "image/png", buffer: tinyPng });
    await expect(page.getByText("Photo added")).toBeVisible();
    await save.click();
    await expect(page.getByRole("link", { name: `Receive ${po}` })).toHaveCount(0);
    await expect(page.getByText("Damage noted").filter({ visible: true }).first()).toBeVisible();

    // Everything is in: schedule the delivery with the worker.
    await page.goto(`/orders/view?number=${number}`);
    await expect(page.getByText("Received", { exact: true }).first()).toBeVisible();
    await page.getByRole("link", { name: "Schedule delivery" }).click();
    await page.getByLabel(/^Delivery date/).fill(inDays(3));
    await page.getByLabel(/^Delivery address/).fill("House 12, DHA Phase 5");
    await page.getByRole("checkbox", { name: new RegExp(worker) }).check();
    await page.getByRole("button", { name: "Schedule delivery" }).click();
    await expect(page.getByRole("heading", { name: /^Delivery DL-\d{6}$/ })).toBeVisible();
    await expect(page.getByText(`${worker} · Salesman`, { exact: false })).toBeVisible();
    await expect(page.getByText("Rs. 44,000").first()).toBeVisible();

    // Delivered: the receiver's name and the balance collected. The proof photo is optional.
    await page.getByRole("button", { name: "Mark delivered" }).click();
    const form = page.getByRole("region", { name: "Delivered to the customer" });
    await form.getByLabel(/^Received by/).fill("Mr. Imran Khan");
    await expect(form.getByText(/^Proof photo \(optional\)/)).toBeVisible();
    await form.getByLabel(/^Money collected now/).fill("40000");
    await expect(form.getByText("The customer will still owe 4,000.")).toBeVisible();
    await expect(form.getByRole("button", { name: "Save" })).toBeDisabled(); // a reason is needed
    await form.getByLabel(/^Money collected now/).fill("44000");
    await form.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText(/^Delivered on .* to Mr\. Imran Khan$/)).toBeVisible();

    await page.goto(`/orders/view?number=${number}`);
    await expect(page.getByText("Closed", { exact: true }).first()).toBeVisible();
    await expect(page.getByText("Paid", { exact: true }).first()).toBeVisible();
    await expect(page.getByText(/^Delivered \(DL-/)).toBeVisible();
  });
});

test.describe("as manager, money", () => {
  test.use({ storageState: stateFile("manager") });

  test("an expense shows in the cash book, and is reversed rather than deleted", async ({ page }) => {
    const what = unique("Guest tea");
    await page.goto("/expenses");
    await page.getByRole("button", { name: "Add expense" }).click();
    const form = page.getByRole("region", { name: "New expense" });
    await form.getByLabel(/^Category/).selectOption({ label: "Refreshments (lunch, tea)" });
    await form.getByLabel(/^Description/).fill(what);
    await form.getByLabel(/^Amount/).fill("800");
    await form.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText(what).filter({ visible: true })).toBeVisible();

    await page.goto("/finance/cash-book");
    await expect(page.getByText(new RegExp(`EX-\\d{6} ${what}`)).filter({ visible: true })).toBeVisible();

    await page.goto("/expenses");
    const number = (await page.getByRole("button", { name: /^Reverse EX-/ }).filter({ visible: true }).first().getAttribute("aria-label"))!;
    await page.getByRole("button", { name: number }).filter({ visible: true }).first().click();
    await page.getByRole("region", { name: /^Reverse EX-/ }).getByLabel(/^Reason/).fill("Entered twice");
    await page.getByRole("region", { name: /^Reverse EX-/ }).getByRole("button", { name: "Reverse" }).click();
    await expect(page.getByRole("button", { name: number })).toHaveCount(0);
  });

  test("money is moved from cash to bank, and the day-close form asks for a reason when the count is off", async ({ page }) => {
    await page.goto("/finance/cash-book");
    await expect(page.getByRole("heading", { name: "Cash book", level: 1 })).toBeVisible();
    const bankBefore = await page.getByTestId("closing-bank").textContent();
    await page.getByRole("button", { name: "Move money" }).click();
    const move = page.getByRole("region", { name: "Move money between cash, bank and card" });
    await move.getByLabel(/^Amount/).fill("1000");
    await move.getByLabel(/^Note/).fill("Deposit");
    await move.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText(/TR-\d{6} Cash to Bank: Deposit/).filter({ visible: true }).first()).toBeVisible();
    await expect(page.getByTestId("closing-bank")).not.toHaveText(bankBefore!);

    // Only the form: closing the day here would stop the other tests' payments.
    await page.getByRole("button", { name: "Close the day" }).click();
    const close = page.getByRole("region", { name: "Count the cash and close today" });
    const book = Number((await close.locator("dd").textContent())!.replace(/[^\d-]/g, ""));
    await close.getByLabel(/^Cash counted/).fill(String(book - 500));
    await expect(close.getByText("Short by Rs. 500")).toBeVisible();
    await expect(close.getByRole("button", { name: "Close the day" })).toBeDisabled();
    await close.getByLabel(/^Reason/).fill("Change given twice");
    await expect(close.getByRole("button", { name: "Close the day" })).toBeEnabled();
    await close.getByRole("button", { name: "Close", exact: true }).click();
  });

  test("a worker's salary is paid for a month, and a factory is paid against its factory order", async ({ page }) => {
    const worker = unique("Naveed");
    await page.request.post("/api/workers/roles", { data: { name: "Driver", sortOrder: 10 } }); // may already be on the list
    const created = await page.request.post("/api/workers", { data: { name: worker, phone: randomPhone(), role: "Driver", monthlySalary: 32000 } });
    expect(created.ok()).toBeTruthy();
    await page.goto("/workers");
    // Pay opens in a panel at the side, over the list; Esc closes it.
    const panel = page.getByRole("dialog", { name: `Pay ${worker}` });
    await page.getByRole("button", { name: `Pay ${worker}` }).filter({ visible: true }).click();
    await expect(panel).toBeVisible();
    await page.keyboard.press("Escape");
    await expect(panel).toHaveCount(0);
    await page.getByRole("button", { name: `Pay ${worker}` }).filter({ visible: true }).click();
    const pay = panel.getByRole("region", { name: `Pay ${worker}` });
    await expect(pay.getByLabel(/^Salary to pay/)).toHaveValue("32000"); // their monthly salary, filled in
    await expect(panel.getByText("Nothing paid yet.")).toBeVisible();
    await pay.getByRole("button", { name: "Pay 32,000" }).click();
    await expect(pay).toHaveCount(0); // saved and closed
    await page.getByRole("button", { name: `Pay ${worker}` }).filter({ visible: true }).click();
    await expect(page.getByText(/^Salary for /)).toBeVisible();
    // Already paid for this month: nothing more is filled in.
    await expect(page.getByRole("region", { name: `Pay ${worker}` }).getByLabel(/^Salary to pay/)).toHaveValue("0");

    // A factory order (2 × 5,000 + 5,000 cost), paid in part before the goods arrive.
    const number = await placeSaleOrder(page.request, 0);
    const so = await (await page.request.get(`/api/sale-orders/${number}`)).json();
    const factories = await (await page.request.get("/api/factories")).json();
    const placed = await page.request.post("/api/purchase-orders", {
      data: { saleOrderNumber: number, factoryId: factories[0].id, expectedDate: inDays(10), lines: so.lines.map((l: { id: string }) => ({ saleOrderLineId: l.id, unitCost: 5000 })) },
    });
    const po = (await placed.json()).number as string;
    await page.goto(`/factory-orders/view?number=${po}`);
    const section = page.getByRole("region", { name: "Payments to the factory" });
    await expect(section.getByText("Nothing paid yet.")).toBeVisible();
    await section.getByRole("button", { name: "Pay factory" }).click();
    const form = page.getByRole("region", { name: new RegExp(`^Pay .* for ${po}$`) });
    await form.getByLabel(/^Amount/).fill("15001");
    await expect(form.getByRole("button", { name: "Pay" })).toBeDisabled();
    await form.getByLabel(/^Amount/).fill("6000");
    await form.getByRole("button", { name: "Pay" }).click();
    await expect(section.getByText(/^FP-\d{6}/)).toBeVisible();
    await expect(section.getByText("Rs. 6,000").first()).toBeVisible();
  });
});

test.describe("as manager, reports", () => {
  test.use({ storageState: stateFile("manager") });

  test("each report opens for the chosen dates and downloads as Excel and PDF", async ({ page }) => {
    await page.goto("/reports");
    await expect(page.getByRole("heading", { name: "Reports", level: 1 })).toBeVisible();
    await expect(page.getByTestId("net-profit")).toContainText("Rs.");
    await page.getByRole("button", { name: "This year" }).click();
    await expect(page.getByTestId("net-profit")).toContainText("Rs.");

    await page.getByRole("button", { name: "Balance sheet" }).click();
    await expect(page.getByText("Both sides match.")).toBeVisible();
    await expect(page.getByText("Profit to date").first()).toBeVisible();

    for (const report of ["Sales", "Purchases", "Customers owe", "Owed to factories", "Commission", "Profit per order"]) {
      await page.getByRole("button", { name: report, exact: true }).click();
      await expect(page.getByRole("button", { name: report, exact: true })).toHaveAttribute("aria-pressed", "true");
    }

    const excel = page.waitForEvent("download");
    await page.getByRole("link", { name: "Excel" }).click();
    expect((await excel).suggestedFilename()).toMatch(/^order-profit-.*\.xlsx$/);
    const pdf = page.waitForEvent("download");
    await page.getByRole("link", { name: "PDF" }).click();
    expect((await pdf).suggestedFilename()).toMatch(/^order-profit-.*\.pdf$/);
  });
});

/** On a PDF preview screen: the PDF shows in the page, and Download PDF saves it. */
async function expectPdfPreview(page: Page, title: string, fileName: string) {
  await expect(page.getByRole("heading", { name: title })).toBeVisible();
  const frame = page.locator(`iframe[title="${title}"]`);
  await expect(frame).toBeVisible();
  const shown = await page.request.get((await frame.getAttribute("src"))!);
  expect(shown.headers()["content-type"]).toContain("application/pdf");
  expect(shown.headers()["content-disposition"]).toContain("inline");
  expect((await shown.body()).subarray(0, 4).toString()).toBe("%PDF");
  const download = page.waitForEvent("download");
  await page.getByRole("link", { name: "Download PDF" }).click();
  expect((await download).suggestedFilename()).toBe(fileName);
}

test("a salesman views the invoice for their Sale Order on screen, then downloads it", async ({ page }) => {
  const number = await placeSaleOrder(page.request, 5_000);
  await page.goto(`/orders/view?number=${number}`);
  await page.getByRole("link", { name: "View invoice" }).click();
  await expectPdfPreview(page, `Invoice ${number}`, `Invoice-${number}.pdf`);
  await page.getByRole("link", { name: "Back to the Sale Order" }).click();
  await expect(page.getByRole("heading", { name: `Sale Order ${number}` })).toBeVisible();
});

test("salesman commission: the admin adds a salesman with a login and a %, the completed order earns it, and it is paid", async ({ browser }) => {
  // The admin adds the salesman on the Staff page, giving them a login there.
  const admin = await browser.newContext({ storageState: stateFile("admin") });
  const ap = await admin.newPage();
  const userName = `ali${Date.now().toString(36)}`;
  const fullName = unique("Ali Commission");
  await ap.goto("/workers");
  await expect(ap.getByRole("heading", { name: "Staff", level: 1 })).toBeVisible();
  await ap.getByRole("button", { name: "Add staff member" }).click();
  const form = ap.getByRole("region", { name: "New staff member" });
  await form.getByLabel(/^Name/).fill(fullName);
  await form.getByLabel(/^Phone/).fill(randomPhone());
  await expect(form.getByLabel(/^Role/)).toHaveValue("Salesman");
  await form.getByLabel(/^Commission type/).selectOption({ label: "% of the Sale Order amount" });
  await form.getByLabel(/^Commission %/).fill("2");
  await form.getByRole("radio", { name: "Yes" }).click();
  const radios = form.getByRole("radio", { name: "Create a new login" });
  if (await radios.count()) await radios.check();
  const save = form.getByRole("button", { name: "Save" });
  await expect(save).toBeDisabled(); // a username and password are needed
  await form.getByLabel(/^Username/).fill(userName);
  await form.getByLabel(/^Password/).fill(devPassword());
  await save.click();
  await expect(ap.getByText(userName).filter({ visible: true })).toBeVisible();
  await admin.close();

  const manager = await browser.newContext({ storageState: stateFile("manager") });
  const mp = await manager.newPage();

  // The salesman takes an order paid in full; the manager completes it.
  const salesman = await browser.newContext({ storageState: { cookies: [], origins: [] } });
  const signedIn = await salesman.request.post("/api/auth/sign-in", { data: { userName, password: devPassword() } });
  expect(signedIn.ok()).toBeTruthy();
  const number = await placeSaleOrder(salesman.request, 54_000);
  await salesman.close();
  await completeOrder(mp.request, number);

  // 2% of 54,000 = 1,080 is owed; part of it is paid.
  await mp.goto("/workers");
  await mp.getByRole("button", { name: `Pay ${fullName}` }).filter({ visible: true }).click();
  const pay = mp.getByRole("region", { name: `Pay ${fullName}` });
  await expect(pay.getByText(number)).toBeVisible(); // the order the commission is owed on
  await expect(pay.getByLabel(/^Commission to pay/)).toHaveValue("1080"); // filled in with what is owed
  await pay.getByLabel(/^Commission to pay/).fill("1081");
  await expect(pay.getByText("That's more than the commission owed.")).toBeVisible();
  await pay.getByLabel(/^Commission to pay/).fill("1000");
  await pay.getByRole("button", { name: "Pay 1,000" }).click();
  await expect(pay).toHaveCount(0);
  await mp.getByRole("button", { name: `Pay ${fullName}` }).filter({ visible: true }).click();
  await expect(mp.getByText(/^Commission · .* · CP-\d{6}/)).toBeVisible();
  await expect(mp.getByRole("region", { name: `Pay ${fullName}` }).getByLabel(/^Commission to pay/)).toHaveValue("80"); // still owed
  await mp.goto("/reports?r=commission");
  await expect(mp.getByRole("heading", { name: new RegExp(fullName) })).toBeVisible();
  await manager.close();
});

test.describe("as manager, staff roles", () => {
  test.use({ storageState: stateFile("manager") });

  test("a job role is added on the Staff page and offered for new staff without an app login", async ({ page }) => {
    const role = unique("Polisher");
    await page.goto("/workers");
    await page.getByRole("button", { name: "Roles" }).click();
    const roles = page.getByRole("region", { name: "Roles" });
    await expect(roles.getByText("Salesman", { exact: true })).toBeVisible();
    await roles.getByRole("button", { name: "Add role" }).click();
    await page.getByLabel(/^Role name/).fill(role);
    await page.getByRole("button", { name: "Save" }).click();
    await expect(roles.getByText(role)).toBeVisible();
    await roles.getByRole("button", { name: "Close" }).click();

    await page.getByRole("button", { name: "Add staff member" }).click();
    const form = page.getByRole("region", { name: "New staff member" });
    await form.getByLabel(/^Role/).selectOption(role);
    await form.getByLabel(/^Name/).fill(unique("Javed"));
    await form.getByLabel(/^Phone/).fill(randomPhone());
    await form.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText(role).filter({ visible: true }).first()).toBeVisible();
  });
});

test.describe("as manager, fixed commission", () => {
  test.use({ storageState: stateFile("manager") });

  test("a salesman's commission is a % or a fixed amount per Sale Order, not both", async ({ page }) => {
    const name = unique("Fixed Rate");
    await page.goto("/workers");
    await page.getByRole("button", { name: "Add staff member" }).click();
    const form = page.getByRole("dialog", { name: "New staff member" }).getByRole("region", { name: "New staff member" });
    await form.getByLabel(/^Name/).fill(name);
    await form.getByLabel(/^Phone/).fill(randomPhone());
    await expect(form.getByLabel(/^Commission type/)).toHaveValue("none");
    await form.getByLabel(/^Commission type/).selectOption({ label: "% of the Sale Order amount" });
    await form.getByLabel(/^Commission %/).fill("2");
    // Switching to fixed replaces the %: only one box is shown.
    await form.getByLabel(/^Commission type/).selectOption({ label: "Fixed amount per Sale Order" });
    await expect(form.getByLabel(/^Commission %/)).toHaveCount(0);
    await expect(form.getByLabel(/^Commission per Sale Order/)).toHaveValue("");
    await form.getByLabel(/^Commission per Sale Order/).fill("1000");
    await form.getByRole("button", { name: "Save" }).click();
    await expect(form).toHaveCount(0);
    await expect(page.getByText(name).filter({ visible: true })).toBeVisible();

    const staff = (await (await page.request.get("/api/workers")).json()).find((w: { name: string }) => w.name === name);
    expect(staff.commissionFixed).toBe(1000);
    expect(staff.commissionPercent).toBeNull();

    // Editing opens in the side panel over the list, filled in; Esc closes it unsaved.
    const panel = page.getByRole("dialog", { name: "Edit staff member" });
    await page.getByRole("button", { name: `Edit ${name}` }).filter({ visible: true }).click();
    await expect(panel.getByLabel(/^Commission per Sale Order/)).toHaveValue("1000");
    await page.keyboard.press("Escape");
    await expect(panel).toHaveCount(0);
    await page.getByRole("button", { name: `Edit ${name}` }).filter({ visible: true }).click();
    await panel.getByLabel(/^Commission per Sale Order/).fill("1500");
    await panel.getByRole("button", { name: "Save" }).click();
    await expect(panel).toHaveCount(0);
    const edited = (await (await page.request.get("/api/workers")).json()).find((w: { name: string }) => w.name === name);
    expect(edited.commissionFixed).toBe(1500);
  });
});

test.describe("as manager, printing", () => {
  test.use({ storageState: stateFile("manager") });

  test("a factory order prints as a PDF", async ({ page }) => {
    const number = await placeSaleOrder(page.request, 0);
    const so = await (await page.request.get(`/api/sale-orders/${number}`)).json();
    const factories = await (await page.request.get("/api/factories")).json();
    const placed = await page.request.post("/api/purchase-orders", {
      data: { saleOrderNumber: number, factoryId: factories[0].id, expectedDate: inDays(10), lines: so.lines.map((l: { id: string }) => ({ saleOrderLineId: l.id, unitCost: 5000 })) },
    });
    const po = (await placed.json()).number as string;
    await page.goto(`/factory-orders/view?number=${po}`);
    await page.getByRole("link", { name: "View / print" }).click();
    await expectPdfPreview(page, `Factory order ${po}`, `Factory-order-${po}.pdf`);
  });
});

test.describe("as admin", () => {
  test.use({ storageState: stateFile("admin") });

  test("sees the owner overview and every screen", async ({ page }) => {
    await page.goto("/");
    await expect(page.getByRole("heading", { name: "Owner overview" })).toBeVisible();
    await page.goto("/catalog");
    await expect(page.getByRole("link", { name: "Add design" })).toBeVisible();
    await page.goto("/factories");
    await expect(page.getByRole("button", { name: "Add factory" })).toBeVisible();
    await page.goto("/orders");
    await expect(page.getByRole("link", { name: "New Sale Order" }).filter({ visible: true }).first()).toBeVisible();
  });

  test("settings check the currency code and save", async ({ page }) => {
    // Saves the same values back, so tests running at the same time still see "Rs.".
    await page.goto("/admin/settings");
    const code = page.getByLabel(/^Currency code/);
    await expect(code).toHaveValue("PKR");
    await code.fill("rupees");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Not valid")).toBeVisible();
    await code.fill("PKR");
    await page.getByLabel(/^Address/).fill("Main Boulevard, Gulberg III, Lahore");
    await page.getByLabel(/^Phone/).fill("042-35761234");
    await page.getByLabel(/^Invoice footer note/).fill("Goods once delivered will not be taken back.");
    await page.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText("Saved. Amounts now show like Rs. 228,000.")).toBeVisible();
    await expect(page.getByText("Asia/Karachi")).toBeVisible();
    await page.reload();
    await expect(page.getByLabel(/^Address/)).toHaveValue("Main Boulevard, Gulberg III, Lahore");
  });

  test("the audit log shows who changed a customer", async ({ page }) => {
    const name = unique("Audited Buyer");
    const created = await page.request.post("/api/customers", { data: { name, phone: randomPhone() } });
    expect(created.ok()).toBeTruthy();

    await page.goto("/admin/audit");
    await page.getByLabel("Kind of record").selectOption("Customer");
    await page.getByLabel("Changed by").selectOption(staff.admin.userName);
    const entry = page.getByRole("listitem").filter({ hasText: name }).first();
    await expect(entry).toContainText("Added Customer");
    await expect(entry).toContainText(/CU-\d{6}/);
    await expect(entry).toContainText(staff.admin.userName);
  });

  test("a sign-in with no staff record is listed on the Staff page, has its password reset, and is added to staff", async ({ page }) => {
    const userName = `loose${Date.now().toString(36)}`;
    const made = await page.request.post("/api/admin/users", { data: { userName, fullName: unique("Loose"), role: "Salesman", password: devPassword() } });
    const user = await made.json();
    await page.goto("/workers");
    const section = page.getByRole("region", { name: "Sign-ins with no staff record" });
    await expect(section.getByText(user.fullName)).toBeVisible();
    await expect(section.getByText(staff.admin.fullName)).toBeVisible(); // the first Admin has no staff record either

    await section.getByRole("button", { name: `Reset password: ${user.fullName}` }).click();
    await section.getByLabel(/^New password/).fill(`pw-${Date.now().toString(36)}`);
    await section.getByRole("button", { name: "Save" }).click();
    await expect(section.getByText(`Password changed. Tell ${user.fullName} the new password in person.`)).toBeVisible();

    await section.getByRole("button", { name: `Add to staff: ${user.fullName}` }).click();
    const form = page.getByRole("region", { name: "New staff member" });
    await expect(form.getByLabel(/^Name/)).toHaveValue(user.fullName);
    await expect(form.getByText(`Signs in as ${userName}.`, { exact: false })).toBeVisible();
    await form.getByLabel(/^Phone/).fill(randomPhone());
    await form.getByRole("button", { name: "Save" }).click();
    await expect(form).toHaveCount(0);
    await expect(page.getByText(userName).filter({ visible: true })).toBeVisible(); // now on the staff list, with their login
    await expect(page.getByRole("region", { name: "Sign-ins with no staff record" }).getByText(user.fullName)).toHaveCount(0);
    expect((await (await page.request.get("/api/admin/users")).json()).find((u: { id: string }) => u.id === user.id).staffId).not.toBeNull();
  });

  test("creates a staff account that can then sign in", async ({ page, browser }) => {
    const fullName = unique("New Salesman");
    const userName = `staff${Date.now().toString(36)}${Math.floor(Math.random() * 1000)}`;
    const password = `pw-${Date.now().toString(36)}`;
    await page.goto("/workers");
    await page.getByRole("button", { name: "Add staff member" }).click();
    const form = page.getByRole("region", { name: "New staff member" });
    await form.getByLabel(/^Name/).fill(fullName);
    await form.getByLabel(/^Phone/).fill(randomPhone());
    await form.getByRole("radio", { name: "Yes" }).click();
    await form.getByLabel(/^Username/).fill(userName);
    await form.getByLabel(/^Password/).fill(password);
    await form.getByRole("button", { name: "Save" }).click();
    await expect(page.getByText(fullName).filter({ visible: true })).toBeVisible();

    const fresh = await browser.newContext({ storageState: { cookies: [], origins: [] } });
    const fp = await fresh.newPage();
    await signInByForm(fp, userName, password);
    await expect(fp.getByRole("heading", { name: new RegExp(fullName.split(" ")[0]) })).toBeVisible();
    await fresh.close();
  });
});

const listPages = [
  ["/orders", "All Sale Orders"],
  ["/customers", "Customers"],
  ["/factories", "Factories"],
  ["/catalog", "Furniture catalogue"],
  ["/factory-orders", "Factory orders"],
  ["/receiving", "Receiving"],
  ["/deliveries", "Deliveries"],
  ["/workers", "Staff"],
  ["/expenses", "Expenses"],
  ["/finance/cash-book", "Cash book"],
  ["/reports", "Reports"],
  ["/admin/settings", "Settings"],
  ["/admin/audit", "Audit log"],
  ["/catalog/categories", "Catalogue categories"],
  ["/catalog/other-items", "Other items"],
] as const;

test.describe("layout", () => {
  test.use({ storageState: stateFile("admin") });
  for (const [path, heading] of listPages) {
    test(`${path} loads without sideways scrolling`, async ({ page }) => {
      await page.goto(path);
      await expect(page.getByRole("heading", { name: heading, level: 1 })).toBeVisible();
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth);
      expect(overflow).toBeLessThanOrEqual(0);
    });
  }
});
