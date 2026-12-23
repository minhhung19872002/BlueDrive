/** Pictures that come with BlueDrive (`web/scripts/stock-images.py` draws them into `public/stock`). Their names: `sites.picker.stockNames`. */
export const STOCK_IMAGES = [
  'mountains-morning', 'mountains-sunset', 'hills-green', 'dunes', 'night-peaks', 'city-day', 'city-night', 'leaves',
  'waves-blue', 'waves-teal', 'waves-violet', 'confetti', 'mesh-dawn', 'mesh-ocean', 'mesh-berry', 'mesh-mint',
  'triangles-blue', 'triangles-warm', 'contours-green', 'contours-paper', 'dots-slate', 'dots-light', 'network-blue', 'network-light',
] as const

export type StockImage = (typeof STOCK_IMAGES)[number]

export const stockImageUrl = (name: StockImage, small = false) => `/stock/${name}${small ? '-s' : ''}.webp`
