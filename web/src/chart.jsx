import { CartesianGrid, Legend, Tooltip, XAxis, YAxis } from 'recharts'
import { day, shortDay, units } from './api.js'

// Recharts looks for these as direct children, so this returns a list rather than a component.
export const chartParts = [
  <CartesianGrid key="grid" vertical={false} stroke="var(--line)" />,
  <XAxis key="x" dataKey="week" tickFormatter={shortDay} minTickGap={40} tickLine={false} stroke="var(--line)" tick={{ fill: 'var(--muted)', fontSize: 12 }} />,
  <YAxis key="y" width={56} tickFormatter={units} tickLine={false} axisLine={false} tick={{ fill: 'var(--muted)', fontSize: 12 }} />,
  <Tooltip key="tip" labelFormatter={(w) => `Week of ${day(w)}`} formatter={(v) => units(v)}
    contentStyle={{ background: 'var(--card)', border: '1px solid var(--line)', borderRadius: 6 }} itemStyle={{ color: 'var(--text)' }} />,
  <Legend key="legend" itemSorter={null} formatter={(name) => <span style={{ color: 'var(--text)' }}>{name}</span>} />,
]
