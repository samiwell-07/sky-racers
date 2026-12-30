import { ClassicWorld } from '../../src/world/gen/ClassicWorld';
import { SeededWorld } from '../../src/world/gen/SeededWorld';
import { cityBuildings } from '../../src/world/gen/settlements/cityLayout';
import type { BridgeSpan, RoadPiece } from '../../src/world/gen/settlements/types';
import type { WorldGenerator } from '../../src/world/gen/WorldGenerator';
import { mulberry32 } from '../../src/utils/random';

/** [x, z, height, water (null = dry), biome, paved, sand, canyon factor] */
function samples(world: WorldGenerator, count: number, spread: number, cx = 0, cz = 0): unknown[] {
  const rnd = mulberry32(4242);
  return Array.from({ length: count }, () => {
    const x = cx + (rnd() - 0.5) * spread;
    const z = cz + (rnd() - 0.5) * spread;
    const water = world.waterLevelAt(x, z);
    const s = world.surfaceAt(x, z, { paved: 0, sand: 0 });
    return [x, z, world.heightAt(x, z), water > -Infinity ? water : null, world.biomeAt(x, z), s.paved, s.sand, world.canyonFactor(x, z)];
  });
}

const total = (values: number[]): number => values.reduce((a, b) => a + b, 0);

export default () => ({
  classic: samples(new ClassicWorld(), 800, 16000),
  seeded: [1, 42, 2024, 4294967295].map((seed) => {
    const world = new SeededWorld(seed);
    const a = world.airfield;
    const cities = world.citiesNear(0, 0, 20000);
    const roads = world.roadsNear(a.x, a.z, 9000) as RoadPiece[];
    const bridges = world.bridgesNear(a.x, a.z, 20000) as BridgeSpan[];
    return {
      seed,
      airfield: a,
      samples: [...samples(world, 400, 40000), ...samples(world, 400, 5000, a.x, a.z)],
      cities,
      buildings: cities.slice(0, 2).map((c) => {
        const list = cityBuildings(c, seed);
        return { count: list.length, x: total(list.map((b) => b.x)), height: total(list.map((b) => b.height)), walls: total(list.map((b) => b.wallColor)) };
      }),
      roads: roads.map((r) => [r.roadA, r.roadB, r.index, r.ax, r.az, r.ay, r.by, r.bridge ? 1 : 0]),
      bridges: bridges.map((b) => [b.x, b.z, b.heading, b.halfSpan, b.bottomY, b.deckY, b.openHalfWidth, b.pieces.length, b.piers.length]),
    };
  }),
});
