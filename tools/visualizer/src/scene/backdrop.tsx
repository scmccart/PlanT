import type { ReactElement } from "react";
import { GROUND } from "./objects.tsx";

/** Sky, hills, and ground. */
export function Landscape(): ReactElement {
  return (
    <g>
      <defs>
        <linearGradient id="sky" x1="0" y1="0" x2="0" y2="1">
          <stop offset="0" stopColor="var(--sky-top)" />
          <stop offset="1" stopColor="var(--sky-low)" />
        </linearGradient>
      </defs>
      <rect width={1000} height={GROUND} fill="url(#sky)" />
      <g fill="var(--star)">
        {[70, 160, 270, 390, 470, 610, 700, 820, 930].map((x, index) => (
          <circle key={x} cx={x} cy={24 + ((index * 37) % 80)} r={1 + (index % 3) * 0.5} />
        ))}
      </g>
      <path
        d="M0 220 L110 150 L210 205 L340 118 L470 200 L590 142 L720 208 L850 130 L1000 200 V300 H0 Z"
        fill="var(--ridge-far)"
      />
      <path
        d="M0 262 Q140 205 290 246 T560 240 T800 250 T1000 228 V300 H0 Z"
        fill="var(--ridge-near)"
      />
      <rect y={GROUND} width={1000} height={60} fill="var(--ground)" />
      <rect y={GROUND} width={1000} height={5} fill="var(--ground-edge)" />
    </g>
  );
}

/** The cabin and its table. `repaired` runs from 0, a hole in the roof, to 1. */
export function Cabin({
  x,
  tableX,
  repaired,
}: {
  readonly x: number;
  readonly tableX: number;
  readonly repaired: number;
}): ReactElement {
  const logs = [0, 1, 2, 3, 4];
  return (
    <g data-draw="cabin" data-repaired={repaired === 1}>
      <g transform={`translate(${x - 85} ${GROUND})`}>
        <rect x={-62} y={-84} width={124} height={84} fill="var(--wall)" />
        {logs.map((row) => (
          <path
            key={row}
            d={`M-66 ${-84 + row * 17 + 16} H66`}
            stroke="var(--wall-line)"
            strokeWidth={3}
          />
        ))}
        <rect x={26} y={-54} width={26} height={54} fill="var(--trunk)" />
        <rect
          x={-44}
          y={-62}
          width={34}
          height={28}
          fill="#ffe2a0"
          stroke="var(--trunk)"
          strokeWidth={4}
        />
        <path d="M-78 -82 L0 -142 L78 -82 Z" fill="var(--roof)" />
        <g opacity={1 - repaired}>
          <path d="M14 -116 L30 -112 L46 -98 L34 -90 L20 -94 L8 -102 Z" fill="#1b2023" />
          <path d="M-44 -30 L-24 -26 L-28 -10 L-46 -12 Z" fill="#1b2023" />
        </g>
        <g opacity={repaired} fill="var(--wood-end)" stroke="var(--trunk)" strokeWidth={1.5}>
          <rect x={2} y={-111} width={50} height={9} transform="rotate(36 27 -106)" />
          <rect x={2} y={-101} width={50} height={9} transform="rotate(36 27 -96)" />
          <rect x={-52} y={-30} width={34} height={8} transform="rotate(-5 -35 -26)" />
          <rect x={-52} y={-19} width={34} height={8} transform="rotate(3 -35 -15)" />
        </g>
      </g>
      <g transform={`translate(${tableX} ${GROUND})`} fill="var(--trunk)">
        <rect x={-24} y={-40} width={48} height={6} />
        <rect x={-20} y={-34} width={5} height={34} />
        <rect x={15} y={-34} width={5} height={34} />
      </g>
    </g>
  );
}

/** The open shed where the axe is kept. */
export function Shed({ x }: { readonly x: number }): ReactElement {
  return (
    <g data-draw="shed" transform={`translate(${x} ${GROUND})`}>
      <rect x={-34} y={-78} width={68} height={78} fill="var(--wall-line)" />
      <rect x={-25} y={-66} width={50} height={66} fill="#1b2023" opacity={0.55} />
      <path d="M-44 -76 L-36 -98 L46 -84 V-74 Z" fill="var(--roof)" />
    </g>
  );
}

/** A ring of stones where the fire goes. */
export function FirePit({ x }: { readonly x: number }): ReactElement {
  return (
    <g data-draw="firepit" transform={`translate(${x} ${GROUND})`} fill="var(--iron)">
      {[-24, -12, 0, 12, 24].map((stone) => (
        <ellipse key={stone} cx={stone} cy={-3} rx={8} ry={6} />
      ))}
    </g>
  );
}

/** The bushes where sticks are gathered. */
export function Thicket({ x }: { readonly x: number }): ReactElement {
  return (
    <g data-draw="thicket" transform={`translate(${x + 8} ${GROUND})`} fill="var(--leaf-shade)">
      <ellipse cx={-14} cy={-14} rx={18} ry={16} />
      <ellipse cx={12} cy={-17} rx={21} ry={19} fill="var(--leaf)" />
    </g>
  );
}
