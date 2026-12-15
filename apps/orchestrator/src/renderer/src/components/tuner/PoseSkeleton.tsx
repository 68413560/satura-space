import type { TunerPoseGroup } from '@shared/tuner-poseboard'

type Pt = [number, number]

const BODY: Record<string, Pt> = {
  Head: [60, 16],
  Neck: [60, 34],
  UpperChest: [60, 46],
  Chest: [60, 56],
  Spine: [60, 76],
  Hips: [60, 96],
  RightShoulder: [48, 42],
  RightUpperArm: [38, 46],
  RightLowerArm: [30, 74],
  RightHand: [24, 100],
  RightUpperLeg: [51, 102],
  RightLowerLeg: [49, 140],
  RightFoot: [48, 176],
  RightToes: [46, 186]
}

const HAND: Record<string, Pt> = {
  Hand: [42, 108],
  ThumbProximal: [58, 92],
  ThumbIntermediate: [70, 76],
  ThumbDistal: [80, 60],
  IndexProximal: [55, 62],
  IndexIntermediate: [57, 42],
  IndexDistal: [58, 24],
  MiddleProximal: [44, 58],
  MiddleIntermediate: [44, 36],
  MiddleDistal: [44, 16],
  RingProximal: [33, 62],
  RingIntermediate: [31, 42],
  RingDistal: [30, 25],
  LittleProximal: [23, 70],
  LittleIntermediate: [19, 54],
  LittleDistal: [16, 40]
}

const BODY_LINES: [string, string, string][] = [
  ['body', 'Hips', 'Spine'],
  ['body', 'Spine', 'Chest'],
  ['body', 'Chest', 'UpperChest'],
  ['body', 'UpperChest', 'Neck'],
  ['body', 'Neck', 'Head'],
  ['armR', 'RightShoulder', 'RightUpperArm'],
  ['armR', 'RightUpperArm', 'RightLowerArm'],
  ['armR', 'RightLowerArm', 'RightHand'],
  ['legR', 'Hips', 'RightUpperLeg'],
  ['legR', 'RightUpperLeg', 'RightLowerLeg'],
  ['legR', 'RightLowerLeg', 'RightFoot'],
  ['legR', 'RightFoot', 'RightToes']
]

const FINGERS = ['Thumb', 'Index', 'Middle', 'Ring', 'Little']

function mirror(name: string): string {
  return name.startsWith('Right') ? 'Left' + name.slice(5) : name.startsWith('Left') ? 'Right' + name.slice(4) : name
}

function side(name: string): 'Right' | 'Left' | '' {
  return name.startsWith('Right') ? 'Right' : name.startsWith('Left') ? 'Left' : ''
}

function bodyAt(name: string): Pt | null {
  if (BODY[name]) return BODY[name]
  const m = BODY[mirror(name)]
  return m && side(name) === 'Left' ? [120 - m[0], m[1]] : null
}

function handAt(name: string): Pt | null {
  const s = side(name)
  if (!s) return null
  const p = HAND[name.slice(s.length)]
  if (!p || name.slice(s.length) === 'Hand') return null
  return s === 'Right' ? p : [90 - p[0], p[1]]
}

function region(name: string): string {
  const s = side(name)
  const rest = name.slice(s.length)
  if (!s) return 'body'
  if (FINGERS.some((f) => rest.startsWith(f))) return 'hand' + s[0]
  if (/Leg|Foot|Toes/.test(rest)) return 'leg' + s[0]
  return 'arm' + s[0]
}

function hex(c: string): string {
  return /^#[0-9a-fA-F]{6}$/.test(c) ? c : '#8A97A6'
}

interface Props {
  groups: TunerPoseGroup[]
  chosen: string
  pick: (id: string) => void
}

function Dot({ g, at, on, pick, r }: { g: TunerPoseGroup; at: Pt; on: boolean; pick: (id: string) => void; r: number }): React.JSX.Element {
  return (
    <g data-pose-skel-dot={g.id} data-ti-tip={g.row ? `${g.row} · ${g.title}` : g.title} onClick={() => pick(g.id)} className="cursor-pointer">
      <circle cx={at[0]} cy={at[1]} r={r + 4} fill="transparent" />
      {on && <circle cx={at[0]} cy={at[1]} r={r + 2.5} fill="none" stroke={hex(g.color)} strokeWidth={1.5} />}
      <circle cx={at[0]} cy={at[1]} r={on ? r + 0.5 : r} fill={hex(g.color)} stroke="#1d2027" strokeWidth={1} className="transition-[r] hover:brightness-125" />
    </g>
  )
}

function Hand({ s, groups, chosen, pick }: { s: 'R' | 'L'; groups: TunerPoseGroup[]; chosen: string; pick: (id: string) => void }): React.JSX.Element {
  const full = s === 'R' ? 'Right' : 'Left'
  const at = (part: string): Pt => (s === 'R' ? HAND[part] : [90 - HAND[part][0], HAND[part][1]])
  const lines: [Pt, Pt][] = []
  for (const f of FINGERS) {
    lines.push([at('Hand'), at(f + 'Proximal')], [at(f + 'Proximal'), at(f + 'Intermediate')], [at(f + 'Intermediate'), at(f + 'Distal')])
  }
  const mine = groups.filter((g) => region(g.bone) === 'hand' + s)
  return (
    <svg viewBox="0 0 90 120" className="h-[128px] w-[96px] shrink-0" data-pose-skel-hand={full}>
      <text x={45} y={118} textAnchor="middle" className="fill-ink-3 text-[9px]">{full} hand</text>
      {lines.map(([a, b], i) => (
        <line key={i} x1={a[0]} y1={a[1]} x2={b[0]} y2={b[1]} stroke="rgba(255,255,255,0.28)" strokeWidth={2.2} strokeLinecap="round" />
      ))}
      {mine.map((g) => {
        const p = handAt(g.bone)
        return p ? <Dot key={g.id} g={g} at={p} on={g.id === chosen} pick={pick} r={4} /> : null
      })}
    </svg>
  )
}

export function PoseSkeleton({ groups, chosen, pick }: Props): React.JSX.Element | null {
  const mapped = groups.filter((g) => g.bone && (bodyAt(g.bone) || handAt(g.bone)))
  if (mapped.length === 0) return null
  const used = new Set(mapped.map((g) => region(g.bone)))
  if (used.has('handR')) used.add('armR')
  if (used.has('handL')) used.add('armL')
  const lineOf = (r: string, a: string, b: string): [string, Pt, Pt] | null => {
    const pa = bodyAt(a)
    const pb = bodyAt(b)
    return used.has(r) && pa && pb ? [r, pa, pb] : null
  }
  const lines = [
    ...BODY_LINES.map(([r, a, b]) => lineOf(r, a, b)),
    ...BODY_LINES.filter(([r]) => r !== 'body').map(([r, a, b]) => lineOf(r.slice(0, -1) + 'L', mirror(a), mirror(b)))
  ].filter((l): l is [string, Pt, Pt] => l !== null)
  if (used.has('armR') && used.has('body')) lines.push(['armR', BODY.Chest, BODY.RightShoulder])
  if (used.has('armL') && used.has('body')) lines.push(['armL', BODY.Chest, [120 - BODY.RightShoulder[0], BODY.RightShoulder[1]]])
  const bodyDots = mapped.filter((g) => bodyAt(g.bone) && !handAt(g.bone))
  return (
    <div className="flex shrink-0 items-end gap-1" data-pose-skeleton>
      {used.has('handR') && <Hand s="R" groups={mapped} chosen={chosen} pick={pick} />}
      <svg viewBox="0 0 120 196" className="h-[196px] w-[120px] shrink-0">
        {used.has('body') && <circle cx={BODY.Head[0]} cy={BODY.Head[1] - 2} r={11} fill="none" stroke="rgba(255,255,255,0.22)" strokeWidth={2} />}
        {lines.map(([, a, b], i) => (
          <line key={i} x1={a[0]} y1={a[1]} x2={b[0]} y2={b[1]} stroke="rgba(255,255,255,0.28)" strokeWidth={2.6} strokeLinecap="round" />
        ))}
        {bodyDots.map((g) => (
          <Dot key={g.id} g={g} at={bodyAt(g.bone) as Pt} on={g.id === chosen} pick={pick} r={4.5} />
        ))}
      </svg>
      {used.has('handL') && <Hand s="L" groups={mapped} chosen={chosen} pick={pick} />}
    </div>
  )
}
