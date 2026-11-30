import { useEffect } from 'react'
import PageLoading from './PageLoading'

/**
 * BlueID mode (docs/chuyen-sang-blueid.md "Thiết kế B4"): BlueDrive Desktop opens /connect/authorize on the server; the server sends the
 * browser on to BlueID, where the desktop signs in as its own public client. Nothing of BlueDrive's session is used here.
 */
export default function DesktopToBlueId() {
  useEffect(() => {
    window.location.replace(`/api/v1/auth/desktop/authorize${window.location.search}`)
  }, [])
  return <PageLoading />
}
