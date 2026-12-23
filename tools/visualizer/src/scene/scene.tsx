import type { ReactElement } from "react";
import type { Drawing, SceneBinding } from "../playback/binding.ts";
import type { SceneState } from "../playback/scene_state.ts";
import { Cabin, FirePit, Landscape, Shed, Thicket } from "./backdrop.tsx";
import { LumberjackPicture } from "./lumberjack.tsx";
import { ObjectPicture } from "./objects.tsx";

/** Draws one moment. The picture is a function of `scene` alone. */
export function Scene({
  scene,
  binding,
  description,
}: {
  readonly scene: SceneState;
  readonly binding: SceneBinding;
  /** What the picture shows, for someone who cannot see it. */
  readonly description: string;
}): ReactElement {
  const { places } = binding;
  const presence = (draw: Drawing): number =>
    scene.objects.find((object) => object.draw === draw)?.presence ?? 0;
  const { lumberjack, acting } = scene;
  // Kept inside the picture when the lumberjack stands near an edge.
  const signX = Math.min(Math.max(lumberjack.x, 110), 890);
  return (
    <svg
      viewBox="0 0 1000 345"
      role="img"
      aria-label={description}
      className="block h-auto w-full select-none"
    >
      <Landscape />
      <Cabin x={places.cabin} tableX={places.table} repaired={presence("repairs")} />
      <Shed x={places.shed} />
      <Thicket x={places.thicket} />
      <FirePit x={places.firepit} />
      {scene.objects.map((object) => (
        <ObjectPicture
          key={object.id}
          object={object}
          scale={scene.spotScale}
          facing={lumberjack.facing}
        />
      ))}
      <LumberjackPicture lumberjack={lumberjack} axe={presence("heldAxe")} fed={presence("fed")} />
      {acting !== null && !acting.bound ? (
        <g data-draw="sign" transform={`translate(${signX} 172)`}>
          <rect x={-105} y={-17} width={210} height={30} rx={4} fill="var(--card)" />
          <path d="M-7 13 H7 L0 22 Z" fill="var(--card)" />
          <text
            y={4}
            textAnchor="middle"
            fontSize={15}
            fontWeight={600}
            fill="var(--card-foreground)"
          >
            {acting.text.length > 26 ? `${acting.text.slice(0, 25)}…` : acting.text}
          </text>
        </g>
      ) : null}
    </svg>
  );
}
