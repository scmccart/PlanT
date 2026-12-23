import type { ReactElement } from "react";
import type { Lumberjack } from "../playback/scene_state.ts";
import { GROUND } from "./objects.tsx";

const TURN: number = Math.PI * 2;

/** Joint angles in degrees. A positive arm angle raises the hand forward. */
interface Pose {
  readonly lean: number;
  readonly arm: number;
  readonly backArm: number;
  readonly leg: number;
  readonly bob: number;
}

const STANDING: Pose = { lean: 0, arm: 12, backArm: -8, leg: 0, bob: 0 };

function poseOf({ pose, phase, x }: Lumberjack): Pose {
  const once = Math.sin(phase * Math.PI);
  switch (pose) {
    case "idle":
      return STANDING;
    case "walk": {
      // The stride follows the distance covered, so his feet keep pace with the ground.
      const stride = Math.sin((x / 46) * TURN);
      return {
        lean: 4,
        arm: stride * 28,
        backArm: -stride * 28,
        leg: stride * 26,
        bob: Math.abs(stride) * -2,
      };
    }
    case "swing": {
      // Three blows: a slow lift, then a fast drop.
      const beat = (phase * 3) % 1;
      const lift = beat < 0.65 ? beat / 0.65 : 1 - (beat - 0.65) / 0.35;
      return { ...STANDING, lean: 12 - lift * 18, arm: 58 + lift * 96, backArm: 50 + lift * 80 };
    }
    case "saw": {
      const pull = Math.sin(phase * TURN * 5);
      return { ...STANDING, lean: 24 + pull * 5, arm: 48 + pull * 16, backArm: 20 };
    }
    case "repair": {
      const tap = Math.abs(Math.sin(phase * TURN * 2.5));
      return { ...STANDING, lean: -2, arm: 88 + tap * 42, backArm: 96 };
    }
    case "eat":
      return { ...STANDING, arm: 118 + Math.sin(phase * TURN * 3) * 14 };
    case "generic":
      return { ...STANDING, arm: 40 + once * 80, backArm: 40 + once * 80, bob: once * -4 };
    case "pickUp":
    case "gather":
    case "light":
      return { ...STANDING, lean: once * 46, arm: 24 + once * 34, backArm: 10 + once * 30 };
  }
}

/** The lumberjack. `axe` is how much of the axe is in his hands, and `fed` shows he has eaten. */
export function LumberjackPicture({
  lumberjack,
  axe,
  fed,
}: {
  readonly lumberjack: Lumberjack;
  readonly axe: number;
  readonly fed: number;
}): ReactElement {
  const pose = poseOf(lumberjack);
  const swinging = lumberjack.pose === "swing";
  const flip = lumberjack.facing === "left" ? -1 : 1;
  return (
    <g
      data-draw="lumberjack"
      data-pose={lumberjack.pose}
      data-x={Math.round(lumberjack.x)}
      transform={`translate(${lumberjack.x} ${GROUND + pose.bob}) scale(${flip} 1)`}
    >
      <Leg angle={-pose.leg} />
      <Leg angle={pose.leg} />
      <g transform={`rotate(${pose.lean} 0 -34)`}>
        <Arm angle={pose.backArm} sleeve="#8f2f22" />
        {swinging ? null : (
          <g opacity={axe} transform="translate(-9 -48) rotate(-24)">
            <AxeInHand />
          </g>
        )}
        <path d="M-11 -34 V-60 Q-11 -68 0 -68 Q11 -68 11 -60 V-34 Z" fill="#b8402e" />
        <path
          d="M-11 -44 H11 M-11 -55 H11 M-4 -67 V-34 M5 -67 V-34"
          stroke="#1f1a1a"
          strokeOpacity={0.45}
          strokeWidth={2}
        />
        <circle cy={-79} r={10} fill="#e3b08c" />
        <path d="M-7 -78 Q-6 -64 3 -65 Q12 -67 10 -78 Q2 -73 -7 -78 Z" fill="#5a3a24" />
        <circle cx={5} cy={-81} r={1.4} fill="#1f1a1a" />
        <path d="M-11 -83 Q-10 -95 0 -95 Q10 -95 11 -83 Z" fill="#23483b" />
        <rect x={-12} y={-86} width={24} height={5} rx={2} fill="#37705c" />
        <Arm angle={pose.arm} sleeve="#b8402e">
          {swinging ? (
            <g opacity={axe} transform="rotate(-100)">
              <AxeInHand />
            </g>
          ) : null}
        </Arm>
      </g>
      {fed > 0 ? (
        <path
          data-draw="fed"
          opacity={fed}
          transform="translate(0 -112)"
          d="M0 8 C-14 -2 -8 -12 0 -5 C8 -12 14 -2 0 8 Z"
          fill="#e5484d"
        />
      ) : null}
    </g>
  );
}

function Leg({ angle }: { readonly angle: number }): ReactElement {
  return (
    <g transform={`translate(0 -34) rotate(${angle})`}>
      <rect x={-5} y={0} width={10} height={29} fill="#34506b" />
      <path d="M-5 27 H6 Q11 29 11 34 H-5 Z" fill="#3a2a1f" />
    </g>
  );
}

function Arm({
  angle,
  sleeve,
  children,
}: {
  readonly angle: number;
  readonly sleeve: string;
  readonly children?: ReactElement | null;
}): ReactElement {
  return (
    <g transform={`translate(0 -61) rotate(${-angle})`}>
      <rect x={-4} y={-2} width={8} height={23} rx={4} fill={sleeve} />
      <g transform="translate(0 23)">
        {children}
        <circle r={4} fill="#e3b08c" />
      </g>
    </g>
  );
}

function AxeInHand(): ReactElement {
  return (
    <g>
      <rect x={-1.75} y={-36} width={3.5} height={48} rx={1.5} fill="var(--wood)" />
      <path d="M0 -37 H11 Q15 -30 11 -23 H0 Z" fill="var(--iron)" />
    </g>
  );
}
