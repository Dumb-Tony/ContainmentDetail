/**
 * The scene, as pure data.
 *
 * Both engines build from this same spec so neither gets an easier scene. A
 * seeded generator rather than Math.random for the same reason — the layouts
 * must be byte-identical between the two builds, and between runs.
 *
 * Contents follow the representative-scene list in docs/ENGINE_SPIKE.md:
 * three rooms plus a connecting corridor, 10 dynamic lights (2 moving), props,
 * fog, and one animated object.
 */

export interface Box {
  x: number;
  y: number;
  z: number;
  w: number;
  h: number;
  d: number;
}

export interface Light {
  x: number;
  y: number;
  z: number;
  colour: number;
  intensity: number;
  range: number;
  moving: boolean;
}

/** Mulberry32. Small, deterministic, adequate for laying out boxes. */
function seeded(seed: number): () => number {
  let a = seed;
  return () => {
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

const random = seeded(0x0c0ffee);

const ROOMS: Box[] = [
  { x: -14, y: 0, z: 0, w: 12, h: 4, d: 12 },
  { x: 0, y: 0, z: 0, w: 10, h: 4, d: 10 },
  { x: 14, y: 0, z: 0, w: 12, h: 4, d: 12 },
];

/** Corridor slabs joining the rooms. */
const CORRIDORS: Box[] = [
  { x: -7, y: 0, z: 0, w: 4, h: 3, d: 3 },
  { x: 7, y: 0, z: 0, w: 4, h: 3, d: 3 },
];

export const FLOORS: Box[] = [...ROOMS, ...CORRIDORS].map((r) => ({
  ...r,
  y: 0,
  h: 0.2,
}));

/** Four walls per room, built as thin boxes. */
export const WALLS: Box[] = ROOMS.flatMap((r) => {
  const t = 0.3;
  return [
    { x: r.x, y: r.h / 2, z: r.z - r.d / 2, w: r.w, h: r.h, d: t },
    { x: r.x, y: r.h / 2, z: r.z + r.d / 2, w: r.w, h: r.h, d: t },
    { x: r.x - r.w / 2, y: r.h / 2, z: r.z, w: t, h: r.h, d: r.d },
    { x: r.x + r.w / 2, y: r.h / 2, z: r.z, w: t, h: r.h, d: r.d },
  ];
});

/** 40 crates and cabinets scattered across the three rooms. */
export const PROPS: Box[] = Array.from({ length: 40 }, () => {
  const room = ROOMS[Math.floor(random() * ROOMS.length)]!;
  const size = 0.4 + random() * 0.8;
  return {
    x: room.x + (random() - 0.5) * (room.w - 2),
    y: size / 2,
    z: room.z + (random() - 0.5) * (room.d - 2),
    w: size,
    h: size,
    d: size,
  };
});

/** 10 dynamic lights, 2 of them moving — a hand torch and a floodlight. */
export const LIGHTS: Light[] = [
  { x: -14, y: 3, z: -3, colour: 0xffd9a0, intensity: 1, range: 14, moving: false },
  { x: -14, y: 3, z: 3, colour: 0xffd9a0, intensity: 1, range: 14, moving: false },
  { x: -10, y: 3, z: 0, colour: 0xa0c8ff, intensity: 0.7, range: 10, moving: false },
  { x: 0, y: 3, z: -3, colour: 0xffffff, intensity: 1.1, range: 12, moving: false },
  { x: 0, y: 3, z: 3, colour: 0xffffff, intensity: 1.1, range: 12, moving: false },
  { x: 10, y: 3, z: 0, colour: 0xa0c8ff, intensity: 0.7, range: 10, moving: false },
  { x: 14, y: 3, z: -3, colour: 0xffd9a0, intensity: 1, range: 14, moving: false },
  { x: 14, y: 3, z: 3, colour: 0xffd9a0, intensity: 1, range: 14, moving: false },
  { x: 0, y: 1.6, z: 0, colour: 0xfff0d0, intensity: 1.4, range: 9, moving: true },
  { x: 6, y: 2.4, z: 0, colour: 0xd8a33c, intensity: 1.2, range: 11, moving: true },
];

export const FOG = { colour: 0x0e1113, density: 0.022 };

/** The one animated prop, standing in for a rotating containment unit. */
export const ANIMATED = { x: 0, y: 1, z: 0, size: 1.2 };

export const CAMERA = { x: 0, y: 6, z: 22, targetY: 1 };
