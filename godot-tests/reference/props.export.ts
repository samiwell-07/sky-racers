import { propsOptionsFor } from '../../src/game/worldSession';
import { generateCell, getFeatures, seededPlacement, type PlacementOptions } from '../../src/world/props/propsPlacement';
import { ClassicWorld } from '../../src/world/gen/ClassicWorld';
import { SeededWorld } from '../../src/world/gen/SeededWorld';
import type { WorldGenerator } from '../../src/world/gen/WorldGenerator';

const sum = (v: number[]): number => v.reduce((a, b) => a + b, 0);

function cells(world: WorldGenerator, options: PlacementOptions, at: Array<[number, number]>): unknown[] {
  return at.map(([i, j]) => {
    const c = generateCell(i, j, 400, options);
    return {
      i, j,
      trees: [c.trees.length, sum(c.trees.map((t) => t.x)), sum(c.trees.map((t) => t.y)), sum(c.trees.map((t) => t.height)), c.trees.filter((t) => t.kind === 'conifer').length],
      rocks: [c.rocks.length, sum(c.rocks.map((r) => r.z)), sum(c.rocks.map((r) => r.y))],
      buildings: [c.buildings.length, sum(c.buildings.map((b) => b.x)), sum(c.buildings.map((b) => b.y)), sum(c.buildings.map((b) => b.wallHeight)), sum(c.buildings.map((b) => b.wallColor))],
    };
  });
}

/** Cells around (x, z). */
const around = (x: number, z: number, r: number): Array<[number, number]> => {
  const out: Array<[number, number]> = [];
  for (let j = -r; j <= r; j++) for (let i = -r; i <= r; i++) out.push([Math.floor(x / 400) + i, Math.floor(z / 400) + j]);
  return out;
};

export default () => {
  const classic = new ClassicWorld();
  const options = propsOptionsFor(classic) as unknown as PlacementOptions;
  const f = getFeatures(options);
  const seeded = new SeededWorld(42);
  const city = seeded.citiesNear(seeded.airfield.x, seeded.airfield.z, 9000)[0]!;
  const so = seededPlacement(42, seeded);
  return {
    classic: cells(classic, options, [...around(0, 0, 3), ...around(500, -2700, 1), ...around(6000, 5000, 1)]),
    seeded: cells(seeded, so, [...around(seeded.airfield.x, seeded.airfield.z, 3), ...around(city.x, city.z, 1)]),
    powerLines: f.powerLines.map((l) => [l.heading, l.pylons[0].x, l.pylons[0].y, l.pylons[0].height, l.pylons[1].z, l.cables[1]![16]![1], l.bounds.minX, l.bounds.maxY]),
    arches: f.arches.map((a) => [a.x, a.heading, a.bottomY, a.deckY, a.uLeft, a.uRight]),
  };
};
