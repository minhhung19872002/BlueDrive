import { useState } from "react";
import {
  Button,
  Checkbox,
  Form,
  Input,
  Modal,
  Popconfirm,
  Select,
  Space,
  Table,
  Tag,
  Typography,
} from "antd";
import { DeleteOutlined, PlusOutlined } from "@ant-design/icons";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { useTranslation } from "react-i18next";
import type { ColumnType } from "@/api/lists";
import {
  addSiteColumn,
  availableSiteColumns,
  deleteSiteColumn,
  listSiteColumns,
  saveSiteColumn,
  termStore,
  type CtColumn,
  type SiteColumn,
} from "@/api/taxonomy";
import { useApiMutation } from "@/hooks/useApiMutation";

const TYPES: ColumnType[] = [
  "text",
  "multiline_text",
  "number",
  "currency",
  "date_time",
  "boolean",
  "choice",
  "multi_choice",
  "person",
  "link",
  "term",
];

function SiteColumnEditor({
  column,
  siteId,
  onClose,
}: {
  column: SiteColumn | null;
  siteId: string;
  onClose: () => void;
}) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const [def, setDef] = useState<CtColumn>(
    column?.column ?? { key: "", name: "", type: "text" },
  );
  const [group, setGroup] = useState(
    column && column.group !== "Custom columns" ? column.group : "",
  );
  const [push, setPush] = useState(true);
  const sets = useQuery({
    queryKey: ["term-store", siteId],
    queryFn: () => termStore(siteId),
    enabled: def.type === "term",
  });
  const setOptions = (sets.data ?? []).flatMap((g) =>
    g.sets.map((s) => ({ value: s.id, label: `${g.name} › ${s.name}` })),
  );
  const set = (patch: Partial<CtColumn>) => setDef((d) => ({ ...d, ...patch }));
  const save = useApiMutation(
    () =>
      saveSiteColumn(
        {
          scope: column?.scope ?? "site",
          scopeId: column?.scopeId ?? siteId,
          group: group || null,
          column: def,
          pushToLists: push,
        },
        column?.id,
      ),
    {
      successMessage: t("taxonomy.saved"),
      onSuccess: () => {
        void qc.invalidateQueries({ queryKey: ["site-columns"] });
        void qc.invalidateQueries({ queryKey: ["lists"] });
        onClose();
      },
    },
  );
  const inUse = !!column && column.used > 0;
  return (
    <Modal
      open
      title={
        column ? t("taxonomy.siteColumns.edit") : t("taxonomy.siteColumns.add")
      }
      onCancel={onClose}
      onOk={() => save.mutate()}
      confirmLoading={save.isPending}
      okButtonProps={{ disabled: !def.name.trim() }}
    >
      <Form layout="vertical">
        <Form.Item label={t("lists.columns.name")} required>
          <Input
            value={def.name}
            maxLength={255}
            onChange={(e) => set({ name: e.target.value })}
            aria-label={t("lists.columns.name")}
          />
        </Form.Item>
        <Form.Item
          label={t("lists.columns.type")}
          extra={inUse ? t("taxonomy.siteColumns.typeLocked") : undefined}
        >
          <Select
            aria-label={t("lists.columns.type")}
            value={def.type}
            disabled={inUse}
            onChange={(type: ColumnType) => set({ type })}
            options={TYPES.map((x) => ({
              value: x,
              label: t(`lists.types.${x}`),
            }))}
          />
        </Form.Item>
        {(def.type === "choice" || def.type === "multi_choice") && (
          <Form.Item label={t("lists.columns.choices")} required>
            <Select
              mode="tags"
              aria-label={t("lists.columns.choices")}
              value={def.choices ?? []}
              onChange={(choices) => set({ choices })}
            />
          </Form.Item>
        )}
        {def.type === "term" && (
          <Form.Item label={t("lists.columns.termSet")} required>
            <Select
              aria-label={t("lists.columns.termSet")}
              value={def.termSetId ?? undefined}
              onChange={(termSetId) => set({ termSetId })}
              options={setOptions}
            />
          </Form.Item>
        )}
        <Form.Item
          label={t("taxonomy.siteColumns.group")}
          extra={t("taxonomy.siteColumns.groupHint")}
        >
          <Input
            value={group}
            maxLength={255}
            onChange={(e) => setGroup(e.target.value)}
            aria-label={t("taxonomy.siteColumns.group")}
          />
        </Form.Item>
        <Checkbox
          checked={!!def.required}
          onChange={(e) => set({ required: e.target.checked })}
        >
          {t("lists.columns.required")}
        </Checkbox>
        {inUse && (
          <div style={{ marginTop: 12 }}>
            <Checkbox
              checked={push}
              onChange={(e) => setPush(e.target.checked)}
            >
              {t("taxonomy.siteColumns.push", { count: column.used })}
            </Checkbox>
          </div>
        )}
      </Form>
    </Modal>
  );
}

/** SP-246: Site settings › Site columns — columns of the organisation, the hub and this site, to add to its lists and libraries. */
export default function SiteColumnsScreen({ siteId }: { siteId: string }) {
  const { t } = useTranslation();
  const qc = useQueryClient();
  const columns = useQuery({
    queryKey: ["site-columns", siteId],
    queryFn: () => listSiteColumns(siteId),
  });
  const [editing, setEditing] = useState<SiteColumn | "new" | null>(null);
  const remove = useApiMutation((id: string) => deleteSiteColumn(id), {
    onSuccess: () => void qc.invalidateQueries({ queryKey: ["site-columns"] }),
  });
  return (
    <Space orientation="vertical" style={{ width: "100%" }}>
      <Typography.Text type="secondary">
        {t("taxonomy.siteColumns.hint")}
      </Typography.Text>
      <Button
        type="primary"
        icon={<PlusOutlined />}
        onClick={() => setEditing("new")}
      >
        {t("taxonomy.siteColumns.add")}
      </Button>
      <Table<SiteColumn>
        rowKey="id"
        size="small"
        loading={columns.isLoading}
        dataSource={columns.data ?? []}
        pagination={false}
        scroll={{ x: "max-content" }}
        columns={[
          {
            title: t("lists.columns.name"),
            key: "name",
            render: (_, r) => (
              <Space>
                <Typography.Text ellipsis style={{ maxWidth: 260 }}>
                  {r.column.name}
                </Typography.Text>
                <Tag>{t(`taxonomy.scopes.${r.scope}`)}</Tag>
              </Space>
            ),
          },
          {
            title: t("lists.columns.type"),
            key: "type",
            render: (_, r) => t(`lists.types.${r.column.type}`),
          },
          {
            title: t("taxonomy.siteColumns.group"),
            key: "group",
            render: (_, r) => (
              <Typography.Text ellipsis style={{ maxWidth: 200 }}>
                {r.group === "Custom columns"
                  ? t("taxonomy.siteColumns.customGroup")
                  : r.group}
              </Typography.Text>
            ),
          },
          {
            title: t("taxonomy.siteColumns.used"),
            key: "used",
            render: (_, r) => r.used,
          },
          {
            key: "a",
            render: (_, r) =>
              r.canEdit && (
                <Space>
                  <Button size="small" onClick={() => setEditing(r)}>
                    {t("common.edit")}
                  </Button>
                  <Popconfirm
                    title={t("taxonomy.siteColumns.deleteConfirm")}
                    onConfirm={() => remove.mutate(r.id)}
                  >
                    <Button
                      size="small"
                      danger
                      icon={<DeleteOutlined />}
                      aria-label={t("common.delete")}
                    />
                  </Popconfirm>
                </Space>
              ),
          },
        ]}
      />
      {editing && (
        <SiteColumnEditor
          column={editing === "new" ? null : editing}
          siteId={siteId}
          onClose={() => setEditing(null)}
        />
      )}
    </Space>
  );
}

/** "Add from site columns" of a list or library: its copy follows later changes pushed from the site column. */
export function AddFromSiteColumns({
  containerId,
  kind,
  workspaceId,
  onAdded,
}: {
  containerId: string;
  kind: "list" | "library";
  workspaceId?: string;
  onAdded: () => void;
}) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const [choice, setChoice] = useState<string>();
  const available = useQuery({
    queryKey: ["site-columns", "for", containerId],
    queryFn: () => availableSiteColumns(containerId, kind, workspaceId),
    enabled: open,
  });
  const add = useApiMutation(
    () =>
      addSiteColumn(containerId, { siteColumnId: choice!, kind, workspaceId }),
    {
      successMessage: t("taxonomy.saved"),
      invalidate: [["site-columns"]],
      onSuccess: () => {
        setOpen(false);
        setChoice(undefined);
        onAdded();
      },
    },
  );
  return (
    <>
      <Button icon={<PlusOutlined />} onClick={() => setOpen(true)}>
        {t("taxonomy.siteColumns.fromSite")}
      </Button>
      {open && (
        <Modal
          open
          title={t("taxonomy.siteColumns.fromSite")}
          onCancel={() => setOpen(false)}
          onOk={() => add.mutate()}
          okText={t("taxonomy.attach")}
          confirmLoading={add.isPending}
          okButtonProps={{ disabled: !choice }}
        >
          <Select
            style={{ width: "100%" }}
            aria-label={t("taxonomy.siteColumns.choose")}
            placeholder={t("taxonomy.siteColumns.choose")}
            loading={available.isLoading}
            value={choice}
            onChange={setChoice}
            notFoundContent={t("taxonomy.siteColumns.none")}
            options={(available.data ?? []).map((c) => ({
              value: c.id,
              label: `${c.column.name} — ${t(`lists.types.${c.column.type}`)} (${c.group === "Custom columns" ? t("taxonomy.siteColumns.customGroup") : c.group})`,
            }))}
          />
        </Modal>
      )}
    </>
  );
}
