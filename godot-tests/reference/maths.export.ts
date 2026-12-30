import { Euler, Quaternion, Vector3 } from 'three';
import { mulberry32 } from '../../src/utils/random';
import { seedFromText, subSeed } from '../../src/utils/seed';

export default () => {
  const rnd = mulberry32(12345);
  const q = (): Quaternion => new Quaternion(rnd() - 0.5, rnd() - 0.5, rnd() - 0.5, rnd() - 0.5).normalize();
  return {
    random: Array.from({ length: 20 }, mulberry32(987654321)),
    seeds: ['12345', '-7', 'hello world', ' Canyon ', '99999999999', '4294967295'].map((text) => ({ text, seed: seedFromText(text) })),
    subSeeds: [1, 2, 3, 11].map((salt) => ({ salt, seed: subSeed(3735928559, salt) })),
    rotations: Array.from({ length: 12 }, () => {
      const a = q();
      const b = q();
      const t = rnd();
      const v = new Vector3(rnd() * 10, rnd() * 10, rnd() * 10);
      const e = new Euler().setFromQuaternion(a, 'YXZ');
      return {
        a: a.toArray(), b: b.toArray(), t, v: v.toArray(),
        product: a.clone().multiply(b).toArray(),
        slerp: a.clone().slerp(b, t).toArray(),
        rotated: v.clone().applyQuaternion(a).toArray(),
        euler: [e.x, e.y, e.z],
        back: new Quaternion().setFromEuler(e).toArray(),
      };
    }),
  };
};