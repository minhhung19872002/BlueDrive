import { ApartmentOutlined, SafetyCertificateOutlined, TeamOutlined, UserOutlined, UsergroupAddOutlined } from '@ant-design/icons'
import type { PrincipalKind } from '@/api/permissions'
import type { PrincipalType } from '@/types/sharing'

const OF_KIND: Partial<Record<PrincipalKind, PrincipalType>> = {
  group: 'group',
  org_unit: 'organization',
  org_unit_tree: 'organization',
  everyone: 'organization',
  space_group: 'space',
  role: 'role',
}

export default function PrincipalIcon({ type, kind }: { type?: PrincipalType; kind?: PrincipalKind }) {
  switch (type ?? (kind && OF_KIND[kind])) {
    case 'group':
      return <TeamOutlined />
    case 'organization':
      return <ApartmentOutlined />
    case 'role':
      return <SafetyCertificateOutlined />
    case 'space':
      return <UsergroupAddOutlined />
    default:
      return <UserOutlined />
  }
}
