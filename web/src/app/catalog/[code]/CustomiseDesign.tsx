"use client";

import { ArrowLeft, Check, Minus, Pencil, Plus } from "lucide-react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useTranslations } from "next-intl";
import { useState } from "react";
import { DesignImage } from "@/components/DesignArt";
import { OrderSteps } from "@/components/OrderFlow";
import { Button, Card, LinkButton, LoadState, Money } from "@/components/ui";
import { ApiError, errorKey, useApiQuery } from "@/lib/api";
import type { CategoryDto, DesignDto, OtherItemDto } from "@/lib/api-types";
import { artFor, defaultQuantities, itemListPrices } from "@/lib/catalog";
import { addDraftItem } from "@/lib/prototype-store";
import { useCan } from "@/lib/session";

export function CustomiseDesign({ code }: { code: string }) {
  const t = useTranslations("customise");
  const tc = useTranslations("common");
  const te = useTranslations("errors");
  const { data: design, error, loading, reload } = useApiQuery<DesignDto>(`/api/catalog/designs/${encodeURIComponent(code)}`);
  const categories = useApiQuery<CategoryDto[]>("/api/catalog/categories");

  if (!design) {
    if (error instanceof ApiError && error.status === 404) {
      return (
        <Card className="p-6 text-center text-sm">
          <p className="mb-4 text-zinc-600">{t("notFound")}</p>
          <LinkButton href="/catalog">{t("back")}</LinkButton>
        </Card>
      );
    }
    return <LoadState loading={loading} error={error} onRetry={reload} loadingText={tc("loading")} errorText={te(errorKey(error))} retryText={tc("retry")} />;
  }
  const categoryName = categories.data?.find((c) => c.id === design.categoryId)?.name;
  return <Customiser key={design.id} design={design} categoryName={categoryName} />;
}

function Customiser({ design, categoryName }: { design: DesignDto; categoryName: string | undefined }) {
  const t = useTranslations("customise");
  const router = useRouter();
  const canEdit = useCan("catalog.edit");
  const art = artFor(categoryName);
  // Items whose category item was switched off are shown only to editors; they can't be sold.
  const items = design.items.filter((i) => i.isActive);

  const [materialId, setMaterialId] = useState<string | null>(design.materials[0]?.id ?? null);
  const [colorId, setColorId] = useState<string | null>(design.colors[0]?.id ?? null);
  // How many of each item; the design's default items start at 1.
  const [quantities, setQuantities] = useState<Record<string, number>>(() => defaultQuantities(design));
  // The agreed price per piece typed for each item; an item not in here follows its catalogue price.
  const [agreedTexts, setAgreedTexts] = useState<Record<string, string>>({});

  // Things sold on their own (mirror, mattress…) can go on the same Sale Order; the design isn't changed.
  const otherItems = (useApiQuery<OtherItemDto[]>("/api/catalog/other-items").data ?? []).filter((o) => o.isActive);
  const [otherQuantities, setOtherQuantities] = useState<Record<string, number>>({});
  const [otherAgreed, setOtherAgreed] = useState<Record<string, string>>({});
  const otherChosen = otherItems.filter((o) => (otherQuantities[o.id] ?? 0) > 0);
  const otherAgreedOf = (o: OtherItemDto) => {
    const typed = otherAgreed[o.id];
    return typed !== undefined ? Number(typed.replace(/[^\d]/g, "")) || 0 : (o.price ?? 0);
  };

  const chosen = items.filter((i) => (quantities[i.id] ?? 0) > 0);
  // Null when prices are hidden (Salesman): then each agreed price must be typed in.
  const listPrices = itemListPrices(design, { materialId, quantities });
  const agreedOf = (id: string) => {
    const typed = agreedTexts[id];
    if (typed !== undefined) return Number(typed.replace(/[^\d]/g, "")) || 0;
    return listPrices?.[id] ?? 0;
  };
  const listTotal =
    listPrices === null || otherChosen.some((o) => o.price === null)
      ? null
      : chosen.reduce((sum, i) => sum + listPrices[i.id] * quantities[i.id], 0) +
        otherChosen.reduce((sum, o) => sum + (o.price ?? 0) * otherQuantities[o.id], 0);
  const total =
    chosen.reduce((sum, i) => sum + agreedOf(i.id) * quantities[i.id], 0) +
    otherChosen.reduce((sum, o) => sum + otherAgreedOf(o) * otherQuantities[o.id], 0);
  const discount = listTotal === null ? 0 : Math.max(0, listTotal - total);
  const pieces = chosen.reduce((s, i) => s + quantities[i.id], 0) + otherChosen.reduce((s, o) => s + otherQuantities[o.id], 0);
  const allPriced =
    chosen.length + otherChosen.length > 0 && chosen.every((i) => agreedOf(i.id) > 0) && otherChosen.every((o) => otherAgreedOf(o) > 0);

  const setQuantity = (id: string, n: number) => setQuantities((q) => ({ ...q, [id]: Math.max(0, n) }));

  const addToOrder = () => {
    const material = design.materials.find((m) => m.id === materialId);
    const color = design.colors.find((c) => c.id === colorId);
    // Snapshot of the design, choices and prices as they are right now.
    if (chosen.length > 0) addDraftItem({
      designId: design.id,
      otherItemId: null,
      designCode: design.code,
      designName: design.name,
      art,
      photoUrl: design.photos[0]?.url ?? null,
      materialId: material?.id ?? null,
      materialName: material?.name ?? null,
      colorId: color?.id ?? null,
      colorName: color?.name ?? null,
      colorHex: color?.hex ?? null,
      lines: chosen.map((i) => ({
        designItemId: i.id,
        name: i.name,
        quantity: quantities[i.id],
        listUnitPrice: listPrices?.[i.id] ?? null,
        agreedUnitPrice: agreedOf(i.id),
      })),
    });
    for (const o of otherChosen) {
      addDraftItem({
        designId: null,
        otherItemId: o.id,
        designCode: "",
        designName: o.name,
        art: "living",
        photoUrl: null,
        materialId: null,
        materialName: null,
        colorId: null,
        colorName: null,
        colorHex: null,
        lines: [{ designItemId: null, name: o.name, quantity: otherQuantities[o.id], listUnitPrice: o.price, agreedUnitPrice: otherAgreedOf(o) }],
      });
    }
    router.push("/orders/new");
  };

  return (
    <>
      <OrderSteps current={2} />
      <div className="mb-3 flex items-center justify-between gap-3">
        <Link href="/catalog" className="inline-flex min-h-10 items-center gap-1 text-sm font-medium text-brand-700">
          <ArrowLeft className="size-4" /> {t("back")}
        </Link>
        {canEdit && (
          <Link href={`/catalog/edit?code=${encodeURIComponent(design.code)}`} className="inline-flex min-h-10 items-center gap-1 text-sm font-medium text-brand-700">
            <Pencil className="size-4" /> {t("editDesign")}
          </Link>
        )}
      </div>

      <div className="grid grid-cols-[minmax(0,1fr)] gap-5 lg:grid-cols-2">
        <Card className="h-fit overflow-hidden">
          <DesignImage photoUrl={design.photos[0]?.url} category={art} alt={design.name} className="aspect-[4/3] w-full" />
          {design.photos.length > 1 && (
            <ul className="flex gap-2 overflow-x-auto px-4 pt-3">
              {design.photos.slice(1).map((p) => (
                <li key={p.id} className="shrink-0">
                  <DesignImage photoUrl={p.url} category={art} alt={design.name} className="size-16 rounded-lg" />
                </li>
              ))}
            </ul>
          )}
          <div className="p-4">
            <h1 className="text-xl font-semibold text-brand-900">{design.name}</h1>
            <p className="text-sm text-zinc-500">{design.code}</p>
            {design.description && <p className="mt-2 text-sm text-zinc-700">{design.description}</p>}
          </div>
        </Card>

        <Card className="p-4">
          <div className="space-y-5">
            <fieldset>
              <legend className="mb-2 text-sm font-semibold">{t("items")}</legend>
              <p className="mb-2 text-xs text-zinc-500">{t("itemsHint")}</p>
              <ul className="space-y-2">
                {items.map((i) => (
                  <ItemRow
                    key={i.id}
                    name={i.name}
                    price={i.price}
                    quantity={quantities[i.id] ?? 0}
                    onQuantity={(n) => setQuantity(i.id, n)}
                    agreedText={agreedTexts[i.id] ?? (listPrices === null ? "" : String(listPrices[i.id] ?? ""))}
                    onAgreed={(text) => setAgreedTexts((a) => ({ ...a, [i.id]: text }))}
                    priceRequired={listPrices === null}
                  />
                ))}
              </ul>
            </fieldset>

            {design.materials.length > 0 && <fieldset>
              <legend className="mb-2 text-sm font-semibold">{t("material")}</legend>
              <div className="flex flex-wrap gap-2">
                {design.materials.map((m) => (
                  <button
                    key={m.id}
                    type="button"
                    aria-pressed={materialId === m.id}
                    onClick={() => setMaterialId(m.id)}
                    className={`min-h-10 rounded-xl px-4 text-sm font-medium ${
                      materialId === m.id ? "bg-brand-700 text-white" : "border border-black/10 bg-white"
                    }`}
                  >
                    {m.name}
                    {m.surcharge !== null && m.surcharge > 0 && <span className="ms-1 opacity-80">(+<Money amount={m.surcharge} />)</span>}
                  </button>
                ))}
              </div>
            </fieldset>}

            {design.colors.length > 0 && <fieldset>
              <legend className="mb-2 text-sm font-semibold">{t("color")}</legend>
              <div className="flex flex-wrap gap-2">
                {design.colors.map((c) => (
                  <button
                    key={c.id}
                    type="button"
                    aria-pressed={colorId === c.id}
                    aria-label={c.name}
                    title={c.name}
                    onClick={() => setColorId(c.id)}
                    style={{ backgroundColor: c.hex }}
                    className={`flex size-11 items-center justify-center rounded-xl border ${
                      colorId === c.id ? "border-brand-800 ring-2 ring-brand-600 ring-offset-2" : "border-black/10"
                    }`}
                  >
                    {colorId === c.id && <Check className="size-5 text-white mix-blend-difference" />}
                  </button>
                ))}
              </div>
              {colorId && <p className="mt-1 text-xs text-zinc-600">{design.colors.find((c) => c.id === colorId)?.name}</p>}
            </fieldset>}

            {otherItems.length > 0 && (
              <fieldset>
                <legend className="mb-2 text-sm font-semibold">{t("otherItems")}</legend>
                <p className="mb-2 text-xs text-zinc-500">{t("otherItemsHint")}</p>
                <ul className="space-y-2">
                  {otherItems.map((o) => (
                    <ItemRow
                      key={o.id}
                      name={o.name}
                      price={o.price}
                      quantity={otherQuantities[o.id] ?? 0}
                      onQuantity={(n) => setOtherQuantities((q) => ({ ...q, [o.id]: Math.max(0, n) }))}
                      agreedText={otherAgreed[o.id] ?? (o.price === null ? "" : String(o.price))}
                      onAgreed={(text) => setOtherAgreed((a) => ({ ...a, [o.id]: text }))}
                      priceRequired={o.price === null}
                    />
                  ))}
                </ul>
              </fieldset>
            )}
          </div>

          <div className="mt-6 space-y-2 border-t border-black/5 pt-4 text-sm">
            <p className="text-xs text-zinc-500">{t(listPrices === null ? "agreedPriceTypeHint" : "agreedPriceHint")}</p>
            {listTotal !== null && (
              <div className="flex justify-between">
                <span className="text-zinc-600">{t("catalogPrice")}</span>
                <Money amount={listTotal} />
              </div>
            )}
            {discount > 0 && (
              <p className="text-amber-800">
                {t("discount")}: <Money amount={discount} />
              </p>
            )}
          </div>

          <div className="mt-4 flex items-center justify-between gap-3 border-t border-black/5 pt-4">
            <div>
              <div className="text-xs text-zinc-500">{t("itemsChosen", { count: pieces })}</div>
              <Money amount={total} className="text-lg font-semibold text-brand-900" />
            </div>
            <Button onClick={addToOrder} disabled={!allPriced}>{t("addToOrder")}</Button>
          </div>
        </Card>
      </div>
    </>
  );
}

/** One item the customer can have: tick it, set how many, and the agreed price per piece. */
function ItemRow({
  name,
  price,
  quantity,
  onQuantity,
  agreedText,
  onAgreed,
  priceRequired,
}: {
  name: string;
  /** Catalogue price per piece; null when hidden from a Salesman. */
  price: number | null;
  quantity: number;
  onQuantity: (n: number) => void;
  agreedText: string;
  onAgreed: (text: string) => void;
  priceRequired: boolean;
}) {
  const t = useTranslations("customise");
  return (
    <li className="flex min-h-12 flex-wrap items-center justify-between gap-x-3 gap-y-1 rounded-xl border border-black/10 px-3 py-1.5">
      <label className="flex min-h-10 flex-1 items-center gap-3 text-sm">
        <input type="checkbox" checked={quantity > 0} onChange={(e) => onQuantity(e.target.checked ? 1 : 0)} className="size-5 accent-brand-700" />
        <span className="min-w-0">
          <span className="block">{name}</span>
          {price !== null && (
            <span className="block text-xs text-zinc-500">
              <Money amount={price} />
            </span>
          )}
        </span>
      </label>
      {quantity > 0 && (
        <span className="flex shrink-0 items-center gap-1.5">
          <button type="button" aria-label={t("less", { name })} onClick={() => onQuantity(quantity - 1)} className="flex size-9 items-center justify-center rounded-lg border border-black/10">
            <Minus className="size-4" />
          </button>
          <span className="w-7 text-center text-sm font-semibold tabular-nums" aria-label={t("quantityOf", { name })}>
            {quantity}
          </span>
          <button type="button" aria-label={t("more", { name })} onClick={() => onQuantity(quantity + 1)} className="flex size-9 items-center justify-center rounded-lg border border-black/10">
            <Plus className="size-4" />
          </button>
        </span>
      )}
      {quantity > 0 && (
        <label className="flex w-full items-center justify-between gap-3 pb-1 text-xs">
          <span className="text-zinc-600">
            {t("pricePerPiece")}
            {priceRequired && " *"}
          </span>
          <input
            inputMode="numeric"
            aria-label={t("agreedPriceFor", { name })}
            value={agreedText}
            onChange={(e) => onAgreed(e.target.value)}
            className="min-h-10 w-32 rounded-lg border border-black/10 px-2 text-end text-sm font-semibold tabular-nums"
          />
        </label>
      )}
    </li>
  );
}
