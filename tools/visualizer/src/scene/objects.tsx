import type { ReactElement } from "react";
import type { Drawing } from "../playback/binding.ts";
import type { SceneObject } from "../playback/scene_state.ts";

/** The height of the ground line in the scene's units. */
export const GROUND = 300;

const CONIFER = /^(pine|spruce|fir|larch|cedar)/i;

function Tree({ object }: { readonly object: SceneObject }): ReactElement {
  // A felled tree tips away from the lumberjack and fades only once it is nearly down.
  const angle = (1 - object.presence) * 84;
  const opacity = Math.min(1, object.presence * 4);
  return (
    <g transform={`rotate(${angle})`} opacity={opacity}>
      <rect x={-6} y={-70} width={12} height={71} rx={2} fill="var(--trunk)" />
      {CONIFER.test(object.label) ? (
        <g fill="var(--leaf-shade)">
          <path d="M0 -178 L30 -118 H-30 Z" />
          <path d="M0 -148 L38 -80 H-38 Z" />
          <path d="M0 -112 L46 -40 H-46 Z" />
        </g>
      ) : (
        <g fill="var(--leaf)">
          <circle cx={-20} cy={-88} r={26} fill="var(--leaf-shade)" />
          <circle cx={21} cy={-92} r={27} />
          <circle cx={0} cy={-124} r={33} />
          <circle cx={-3} cy={-90} r={24} />
        </g>
      )}
    </g>
  );
}

function Log(): ReactElement {
  return (
    <g>
      <rect x={-36} y={-20} width={70} height={20} rx={9} fill="var(--trunk)" />
      <ellipse cx={33} cy={-10} rx={6} ry={10} fill="var(--wood-end)" />
      <ellipse cx={33} cy={-10} rx={3} ry={5} fill="none" stroke="var(--wood)" strokeWidth={1.5} />
    </g>
  );
}

function Firewood(): ReactElement {
  const billets: readonly (readonly [number, number])[] = [
    [-20, -7],
    [0, -7],
    [20, -7],
    [-10, -20],
    [10, -20],
    [0, -33],
  ];
  return (
    <g>
      {billets.map(([x, y]) => (
        <path
          key={`${x},${y}`}
          d={`M${x - 10} ${y + 7} L${x} ${y - 7} L${x + 10} ${y + 7} Z`}
          fill="var(--wood-end)"
          stroke="var(--trunk)"
          strokeWidth={2}
          strokeLinejoin="round"
        />
      ))}
    </g>
  );
}

function Planks(): ReactElement {
  return (
    <g stroke="var(--trunk)" strokeWidth={1}>
      <rect x={-34} y={-8} width={68} height={8} fill="var(--wood)" />
      <rect x={-30} y={-16} width={68} height={8} fill="var(--wood-end)" />
      <rect x={-36} y={-24} width={68} height={8} fill="var(--wood)" />
    </g>
  );
}

function Sticks(): ReactElement {
  return (
    <g stroke="var(--trunk)" strokeWidth={4} strokeLinecap="round">
      <path d="M-24 -4 L22 -12 M-22 -12 L24 -4 M-16 -18 L18 -8 M-20 -8 L14 -19" />
    </g>
  );
}

function Axe(): ReactElement {
  return (
    <g transform="translate(0 -36) rotate(14)">
      <rect x={-2} y={-22} width={4} height={56} rx={2} fill="var(--wood)" />
      <path d="M0 -22 H14 Q18 -14 14 -6 H0 Z" fill="var(--iron)" />
    </g>
  );
}

function Bread(): ReactElement {
  return (
    <path
      d="M-12 0 V-9 Q-16 -18 -5 -18 H7 Q17 -18 13 -9 V0 Z"
      fill="var(--wood)"
      stroke="var(--trunk)"
      strokeWidth={1.5}
    />
  );
}

function Fire(): ReactElement {
  return (
    <g>
      <circle cy={-22} r={46} fill="#ffb347" opacity={0.22} />
      <path d="M-15 -6 Q-22 -30 -3 -48 Q0 -34 8 -40 Q20 -22 14 -6 Z" fill="#ee6a1f" />
      <path d="M-8 -6 Q-10 -20 1 -30 Q10 -18 7 -6 Z" fill="#ffd166" />
    </g>
  );
}

const PICTURES: Readonly<
  Partial<Record<Drawing, (props: { readonly object: SceneObject }) => ReactElement>>
> = {
  tree: Tree,
  log: Log,
  firewood: Firewood,
  planks: Planks,
  sticks: Sticks,
  axe: Axe,
  bread: Bread,
  fire: Fire,
};

/** Drawings that stand on something other than the ground. */
const HEIGHT: Readonly<Partial<Record<Drawing, number>>> = { bread: 40 };
const CARRY_HEIGHT = 52;

/**
 * One object on the ground or in the lumberjack's arms. The cabin's repairs, the axe in his hand,
 * and his meal belong to other pictures, which draw them.
 */
export function ObjectPicture({
  object,
  scale,
  facing,
}: {
  readonly object: SceneObject;
  readonly scale: number;
  /** Which way the lumberjack faces, for what he is carrying. */
  readonly facing: "left" | "right";
}): ReactElement | null {
  const Picture = PICTURES[object.draw];
  if (Picture === undefined) return null;
  const reach = object.carried ? (facing === "left" ? -16 : 16) : 0;
  const lift = object.carried ? CARRY_HEIGHT : (HEIGHT[object.draw] ?? 0);
  const size = object.label === "" ? 1 : object.carried ? 0.7 : scale;
  return (
    <g
      data-object={object.id}
      data-draw={object.draw}
      transform={`translate(${object.x + reach} ${GROUND - lift})`}
    >
      <g transform={`scale(${size})`} opacity={object.draw === "tree" ? 1 : object.presence}>
        <Picture object={object} />
      </g>
      {object.label === "" || object.carried || object.draw === "bread" ? null : (
        <text
          y={24}
          textAnchor="middle"
          fontSize={14}
          fontWeight={600}
          fill="#fff"
          opacity={object.presence}
        >
          {object.label}
        </text>
      )}
    </g>
  );
}
