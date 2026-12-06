import { useMemo, useState } from 'react'
import { Card, Col, Empty, Input, Row, Skeleton, Space, Tag, Tree, Typography, type TreeDataNode } from 'antd'
import { ApartmentOutlined, TeamOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { useOrgTree } from '@/hooks/useLookups'
import type { OrganizationTreeNode } from '@/types/admin'
import { normalizeText } from '@/utils/tree'
import OrgDetailCard from './OrgDetailCard'

/** Every node id (to expand the whole tree). */
function keysOf(nodes: OrganizationTreeNode[]): string[] {
  return nodes.flatMap((n) => [n.id, ...keysOf(n.children)])
}

/** Keep nodes matching the keyword (accent-insensitive) plus their ancestors. */
function filterTree(nodes: OrganizationTreeNode[], term: string): OrganizationTreeNode[] {
  return nodes.flatMap((n) => {
    const children = filterTree(n.children, term)
    const hit = normalizeText(`${n.name} ${n.code}`).includes(term)
    return hit || children.length ? [{ ...n, children: hit && children.length === 0 ? n.children : children }] : []
  })
}

/** Units of the organisation (from BlueID) as a tree, with the details of the selected one. */
export default function OrgTreeView() {
  const { t } = useTranslation()
  const tree = useOrgTree()
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [keyword, setKeyword] = useState('')
  const [expanded, setExpanded] = useState<string[] | null>(null)

  const term = normalizeText(keyword.trim())
  const nodes = useMemo(() => (term ? filterTree(tree.data ?? [], term) : (tree.data ?? [])), [tree.data, term])
  const allKeys = useMemo(() => keysOf(nodes), [nodes])

  const treeData = useMemo<TreeDataNode[]>(() => {
    const toData = (list: OrganizationTreeNode[]): TreeDataNode[] =>
      list.map((n) => ({
        key: n.id,
        title: (
          <Space size={6} wrap={false}>
            <Typography.Text delete={!n.isActive} type={n.isActive ? undefined : 'secondary'}>
              {n.name}
            </Typography.Text>
            <Tag variant="filled">{n.code}</Tag>
            {n.type === 'phong_ban' && <Tag color="blue">{t('org.type.phong_ban')}</Tag>}
            {!n.isActive && <Tag>{t('status.inactive')}</Tag>}
            {n.userCount > 0 && (
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                <TeamOutlined /> {n.userCount}
              </Typography.Text>
            )}
          </Space>
        ),
        icon: <ApartmentOutlined />,
        children: n.children.length ? toData(n.children) : undefined,
      }))
    return toData(nodes)
  }, [nodes, t])

  return (
    <Row gutter={[16, 16]}>
      <Col xs={24} lg={12} xl={11}>
        <Card size="small" title={t('org.treeTitle')}>
          <Input.Search
            allowClear
            placeholder={t('org.treeSearch')}
            onChange={(e) => setKeyword(e.target.value)}
            style={{ marginBottom: 12 }}
          />
          {tree.isLoading ? (
            <Skeleton active paragraph={{ rows: 8 }} />
          ) : treeData.length === 0 ? (
            <Empty description={term ? t('common.noMatch') : t('empty.organizations')} />
          ) : (
            <div className="bd-org-tree">
              <Tree
                showIcon
                blockNode
                treeData={treeData}
                expandedKeys={term ? allKeys : (expanded ?? allKeys)}
                onExpand={(keys) => setExpanded(keys.map(String))}
                selectedKeys={selectedId ? [selectedId] : []}
                onSelect={(keys) => setSelectedId(keys.length ? String(keys[0]) : null)}
              />
            </div>
          )}
        </Card>
      </Col>
      <Col xs={24} lg={12} xl={13}>
        {selectedId ? (
          <OrgDetailCard id={selectedId} />
        ) : (
          <Card size="small">
            <Empty description={t('org.selectNodeHint')} />
          </Card>
        )}
      </Col>
    </Row>
  )
}
