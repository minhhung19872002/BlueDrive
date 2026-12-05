import { useState } from 'react'
import { Tabs } from 'antd'
import { ApartmentOutlined, TableOutlined } from '@ant-design/icons'
import { useTranslation } from 'react-i18next'
import { exportOrganizations } from '@/api/organizations'
import BlueIdManagedNotice from '@/components/BlueIdManagedNotice'
import ExportButtons from '@/components/ExportButtons'
import PageHeader from '@/components/PageHeader'
import { useServerTable } from '@/hooks/useServerTable'
import type { OrganizationFilter } from '@/types/admin'
import { openPrintView } from '@/utils/print'
import OrgTableView from './OrgTableView'
import OrgTreeView from './OrgTreeView'

const INITIAL_FILTER: OrganizationFilter = {}

/** Organisation structure (units from BlueID) as a tree and as a filtered, server-paged table. */
export default function OrganizationsPage() {
  const { t } = useTranslation()
  const table = useServerTable<OrganizationFilter>(INITIAL_FILTER)
  const [tab, setTab] = useState('tree')

  const exportFilter = { ...table.filter, sort: table.params.sort }

  return (
    <>
      <PageHeader
        title={t('menu.organizations')}
        description={t('org.pageHint')}
        extra={
          <ExportButtons
            onExport={(format) => exportOrganizations(exportFilter, format)}
            onPrint={() => openPrintView('/print/organizations', exportFilter)}
          />
        }
      />
      <BlueIdManagedNotice what="units" />
      <Tabs
        activeKey={tab}
        onChange={setTab}
        items={[
          {
            key: 'tree',
            label: (
              <span>
                <ApartmentOutlined /> {t('org.tabTree')}
              </span>
            ),
            children: <OrgTreeView />,
          },
          {
            key: 'table',
            label: (
              <span>
                <TableOutlined /> {t('org.tabTable')}
              </span>
            ),
            children: <OrgTableView table={table} />,
          },
        ]}
      />
    </>
  )
}
