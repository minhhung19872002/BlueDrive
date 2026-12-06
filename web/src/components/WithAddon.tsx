import { Input, InputNumber, Space, type InputNumberProps, type InputProps } from 'antd'
import type { ReactNode } from 'react'

/**
 * `Input` / `InputNumber` with a text addon before or after, the way AntD 5's `addonBefore`/`addonAfter` drew it (AntD 6 deprecates
 * them for `Space.Compact` + `Space.Addon`). Every other prop goes to the input, so a `Form.Item` child keeps its value and id.
 */
interface AddonProps {
  addonBefore?: ReactNode
  addonAfter?: ReactNode
  /** Width of the whole group (the input fills what the addons leave). */
  groupStyle?: React.CSSProperties
}

function Group({ addonBefore, addonAfter, groupStyle, children }: AddonProps & { children: ReactNode }) {
  return (
    <Space.Compact style={groupStyle}>
      {addonBefore != null && addonBefore !== '' && <Space.Addon>{addonBefore}</Space.Addon>}
      {children}
      {addonAfter != null && addonAfter !== '' && <Space.Addon>{addonAfter}</Space.Addon>}
    </Space.Compact>
  )
}

export function AddonInput({ addonBefore, addonAfter, groupStyle, ...input }: AddonProps & InputProps) {
  return (
    <Group addonBefore={addonBefore} addonAfter={addonAfter} groupStyle={{ width: '100%', ...groupStyle }}>
      <Input {...input} />
    </Group>
  )
}

export function AddonInputNumber({ addonBefore, addonAfter, groupStyle, style, ...input }: AddonProps & InputNumberProps<number>) {
  return (
    <Group addonBefore={addonBefore} addonAfter={addonAfter} groupStyle={{ ...style, ...groupStyle }}>
      <InputNumber {...input} style={style ? { flex: 1, minWidth: 0 } : undefined} />
    </Group>
  )
}
