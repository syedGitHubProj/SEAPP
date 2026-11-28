"use client";

import { api } from "./api";

/** Shrinks a large photo to at most 1600 px wide/high as JPEG before upload. Falls back to the original. */
export async function shrink(file: File): Promise<Blob> {
  try {
    const bitmap = await createImageBitmap(file);
    const scale = Math.min(1, 1600 / Math.max(bitmap.width, bitmap.height));
    if (scale === 1 && file.size < 2 * 1024 * 1024) return file;
    const canvas = document.createElement("canvas");
    canvas.width = Math.round(bitmap.width * scale);
    canvas.height = Math.round(bitmap.height * scale);
    canvas.getContext("2d")!.drawImage(bitmap, 0, 0, canvas.width, canvas.height);
    const blob = await new Promise<Blob | null>((resolve) => canvas.toBlob(resolve, "image/jpeg", 0.85));
    return blob ?? file;
  } catch {
    return file;
  }
}

/** Uploads a photo kept as a record (factory invoice, proof of delivery) and returns its id. */
export async function uploadDocumentPhoto(file: File): Promise<{ id: string; url: string }> {
  const body = new FormData();
  const blob = await shrink(file);
  body.append("file", blob, blob === file ? file.name : file.name.replace(/\.\w+$/, "") + ".jpg");
  return api<{ id: string; url: string }>("/api/documents/photos", { method: "POST", body });
}
