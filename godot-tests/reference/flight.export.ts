import { Quaternion, Vector3 } from 'three';
import { DEFAULT_FLIGHT_CONFIG } from '../../src/config/flightConfig';
import { Jet } from '../../src/entities/jet/Jet';
import { GEAR_HEIGHT } from '../../src/entities/jet/JetModel';
import { JET_CATALOG } from '../../src/entities/jet/jetCatalog';
import { GroundHandling } from '../../src/systems/GroundHandling';
import { ClassicWorld } from '../../src/world/gen/ClassicWorld';
import { HeightField } from '../../src/world/terrain/HeightField';

const DT = 1 / 120;

/** Same formula in FlightTests.cs. */
const controlsAt = (t: number) => ({ pitch: Math.sin(t * 0.7) * 0.8, roll: Math.sin(t * 0.45 + 1) * 0.9, throttle: t < 4 ? 1 : t < 7 ? -1 : 0.4 });

function row(jet: Jet): number[] {
  const s = jet.flight.state;
  const t = jet.flight.telemetry;
  return [...s.position.toArray(), ...s.velocity.toArray(), ...s.orientation.toArray(), s.throttle, t.aoa, t.gLoad];
}

export default () => {
  const field = new HeightField(new ClassicWorld());
  return {
    flights: JET_CATALOG.map((def) => {
      const jet = new Jet(def, { ...DEFAULT_FLIGHT_CONFIG, ...def.flight }, false);
      jet.reset({ position: new Vector3(0, 900, 0), orientation: new Quaternion(), speed: 160, throttle: 0.5 });
      jet.flight.wind.set(6, 0, 2);
      const rows: number[][] = [];
      for (let i = 0; i < 1800; i++) {
        jet.airbrake = i > 1000 && i < 1200;
        jet.fixedUpdate(DT, controlsAt(i * DT));
        if (i === 600) jet.damage.apply(0.3);
        if (i % 60 === 59) rows.push(row(jet));
      }
      return { id: def.id, rows };
    }),
    takeoff: (() => {
      const def = JET_CATALOG[0]!;
      const jet = new Jet(def, { ...DEFAULT_FLIGHT_CONFIG }, false);
      const ground = new GroundHandling(field);
      const r = field.runway;
      jet.reset({ position: new Vector3(r.x, r.height + GEAR_HEIGHT, r.z + r.halfLength - 80), orientation: new Quaternion(), speed: 0, throttle: 0 }, true);
      ground.reset(true, 0);
      const rows: number[][] = [];
      for (let i = 0; i < 1800; i++) {
        const t = i * DT;
        jet.fixedUpdate(DT, { pitch: t > 7 ? 0.5 : 0, roll: t > 2 && t < 3 ? 0.4 : 0, throttle: 1 });
        ground.update(jet, DT);
        if (i % 60 === 59) rows.push([...row(jet), ground.grounded ? 1 : 0]);
      }
      return rows;
    })(),
  };
};
