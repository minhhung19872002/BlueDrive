import { theme } from 'antd'
import { Bar, BarChart, Cell, Legend, Pie, PieChart, ResponsiveContainer, Tooltip, XAxis, YAxis } from 'recharts'
import { useTranslation } from 'react-i18next'

/**
 * Categorical slots in a fixed order (validated: lightness band, chroma, colour-blind and normal-vision separation — dataviz skill
 * validate_palette.js, light on #ffffff and dark on #141414). Light-surface contrast is under 3:1 for four of them: the counts are always shown
 * as numbers next to the chart, never by colour alone.
 */
const LIGHT = ['#257de0', '#f47230', '#00b894', '#f2a600', '#ee7fac', '#008a17', '#6a4ce2']
const DARK = ['#338ced', '#e76624', '#00a888', '#d28e05', '#e24d8b', '#0aac23', '#9887ef']
/** At most this many values get a colour of their own; the rest fold into "Other" (never a generated 8th hue). */
const MAX_SLICES = 7

export interface StatsSlice {
  label: string
  count: number
}

function isDark(color: string) {
  const m = /^#?([0-9a-f]{2})([0-9a-f]{2})([0-9a-f]{2})/i.exec(color)
  if (!m) return false
  const [r, g, b] = m.slice(1).map((x) => parseInt(x, 16) / 255)
  return 0.2126 * r + 0.7152 * g + 0.0722 * b < 0.5
}

/** Keeps the values in their own order (a value keeps its colour while counts change); beyond seven, the smallest fold into "Other". */
function fold(slices: StatsSlice[], other: string): StatsSlice[] {
  if (slices.length <= MAX_SLICES) return slices
  const kept = new Set([...slices].sort((a, b) => b.count - a.count).slice(0, MAX_SLICES - 1))
  const rest = slices.filter((s) => !kept.has(s)).reduce((n, s) => n + s.count, 0)
  return [...slices.filter((s) => kept.has(s)), { label: other, count: rest }]
}

/** "Bảng số liệu nhanh" as a chart (SharePoint's Quick chart over list data): one-hue bars, or a donut with a legend. */
export default function StatsChart({ kind, slices }: { kind: 'bar' | 'pie'; slices: StatsSlice[] }) {
  const { t } = useTranslation()
  const { token } = theme.useToken()
  const dark = isDark(token.colorBgContainer)
  const palette = dark ? DARK : LIGHT
  const data = fold(slices, t('news.other'))
  const otherIndex = slices.length > MAX_SLICES ? data.length - 1 : -1
  const fill = (i: number) => (i === otherIndex ? token.colorTextQuaternary : palette[i])
  const axis = { fontSize: 12, fill: token.colorTextSecondary }
  const height = kind === 'bar' ? Math.max(120, data.length * 32 + 24) : 260
  return (
    <div style={{ width: '100%', height }} role="img" aria-label={t('news.countsChart')}>
      <ResponsiveContainer>
        {kind === 'bar' ? (
          <BarChart data={data} layout="vertical" margin={{ top: 4, right: 16, bottom: 4, left: 8 }}>
            <XAxis type="number" allowDecimals={false} tick={axis} axisLine={false} tickLine={false} />
            <YAxis type="category" dataKey="label" width={140} tick={axis} axisLine={false} tickLine={false} />
            <Tooltip cursor={{ fill: token.colorFillTertiary }} contentStyle={{ background: token.colorBgElevated, color: token.colorText, border: 'none' }} />
            <Bar dataKey="count" name={t('news.total')} fill={palette[0]} radius={[0, 4, 4, 0]} barSize={18} isAnimationActive={false} />
          </BarChart>
        ) : (
          <PieChart>
            <Pie data={data} dataKey="count" nameKey="label" innerRadius="50%" outerRadius="80%" isAnimationActive={false}>
              {data.map((d, i) => <Cell key={d.label} fill={fill(i)} stroke={token.colorBgContainer} strokeWidth={2} />)}
            </Pie>
            <Tooltip contentStyle={{ background: token.colorBgElevated, color: token.colorText, border: 'none' }} />
            <Legend verticalAlign="bottom" iconType="circle" wrapperStyle={{ fontSize: 12 }}
              formatter={(value: string) => <span style={{ color: token.colorText }}>{value}</span>} />
          </PieChart>
        )}
      </ResponsiveContainer>
    </div>
  )
}
