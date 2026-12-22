import { api } from "./client";

/** The kinds of sensitive content the server recognises (ContentDetectors). */
export const CONTENT_DETECTORS = [
  "vn_citizen_id",
  "vn_tax_code",
  "vn_social_insurance",
  "passport",
  "credit_card",
  "iban",
  "us_ssn",
  "phone",
  "email",
] as const;

/** Spec 7.1: sensitivity labels (not for information classified as state secret). */
export interface Label {
  id: string;
  name: string;
  color: string;
  description: string;
  priority: number;
  blockExternal: boolean;
  blockAnyoneLinks: boolean;
  viewOnlyOutsideSpace: boolean;
  watermark: boolean;
  blockSync: boolean;
  isActive: boolean;
  /** OD-187: kinds of content, or phrases, that put this label on a file by themselves. */
  autoDetectors: string[];
  autoKeywords: string[];
  autoMinCount: number;
  /** OD-145: years a retention policy keeps what carries this label. */
  retentionYears?: number | null;
}

export interface ItemLabelInfo {
  label: Label | null;
  source: string | null;
  own: Label | null;
  canChange: boolean;
  /** Put on by the content of the file, not by a person. */
  automatic: boolean;
}

export async function listLabels(): Promise<Label[]> {
  const { data } = await api.get<Label[]>("/labels");
  return data;
}

export async function saveLabel(
  id: string | null,
  body: Omit<Label, "id">,
): Promise<void> {
  if (id) await api.put(`/admin/labels/${id}`, body);
  else await api.post("/admin/labels", body);
}

export async function getItemLabel(itemId: string): Promise<ItemLabelInfo> {
  const { data } = await api.get<ItemLabelInfo>(`/items/${itemId}/label`);
  return data;
}

export async function setItemLabel(
  itemId: string,
  labelId: string | null,
  reason: string | null,
): Promise<void> {
  await api.put(`/items/${itemId}/label`, { labelId, reason });
}
