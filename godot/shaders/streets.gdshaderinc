// City streets drawn on the ground: asphalt with markings, sidewalks, crossings, and traffic that is
// only seen from above. Block size and street width match Megacity.cs.
// Needs air.gdshaderinc and noise_map.

// xy = middle, z = radius (0 = no city); and cosine, sine of its heading, street level.
uniform vec3 city_place[4];
uniform vec3 city_turn[4];
uniform float now = 0.0;

const float PITCH = 110.0;
const float ROAD = 9.0;

float street_hash(vec2 p) {
	return fract(sin(dot(p, vec2(41.3, 289.1))) * 43758.5453);
}

// Cars in one direction of one street: `l` along it, `a` across it.
vec4 cars(float l, float a, float lane, float street, float way) {
	float speed = 11.0 + 5.0 * street_hash(vec2(street, lane)), s = (l * way - now * speed) / 26.0 + street_hash(vec2(lane, street)) * 9.0;
	vec2 cell = vec2(floor(s), street * 3.7 + lane);
	float here = step(street_hash(cell), 0.52), at = (fract(s) - 0.5) * 26.0 + (street_hash(cell + 7.0) - 0.5) * 16.0;
	vec2 d = abs(vec2(at, a - lane));
	float body = here * step(d.x, 2.3) * step(d.y, 0.95), roof = step(d.x, 1.1) * step(d.y, 0.8);
	float pick = street_hash(cell + 3.0);
	vec3 paint = pick < 0.35 ? vec3(0.55) : pick < 0.6 ? vec3(0.03) : pick < 0.75 ? vec3(0.30, 0.03, 0.02) : pick < 0.88 ? vec3(0.03, 0.07, 0.20) : vec3(0.60, 0.40, 0.04);
	return vec4(mix(paint, vec3(0.02, 0.025, 0.03), roof * 0.8), body);
}

// Returns the ground's color in the city (rgb) and how much it replaces the natural one (a).
// `paved` tells built-up blocks from parks and gardens; lamp light is added to `glow`.
vec4 city_ground(vec3 pos, float dist, float paved, inout vec3 glow) {
	for (int i = 0; i < 4; i++) {
		vec2 d = pos.xz - city_place[i].xy;
		float r = city_place[i].z, l2 = dot(d, d);
		if (l2 >= r * r || pos.y < city_turn[i].z - 1.2) {
			continue;
		}
		float c = city_turn[i].x, s = city_turn[i].y;
		vec2 q = vec2(d.x * c - d.y * s, d.x * s + d.y * c), street = round(q / PITCH), k = q - street * PITCH, a = abs(k);
		float px = max(fwidth(q.x), fwidth(q.y)), near = min(a.x, a.y), soft = px * 0.7 + 0.05;
		bool north = a.x < a.y;
		float across = north ? k.x : k.y, along = north ? q.y : q.x, cross_at = north ? a.y : a.x, name = north ? street.x : street.y + 50.0;
		vec4 grain = texture(noise_map, pos.xz * 0.21), wide = texture(noise_map, pos.xz * 0.013);
		vec3 asphalt = vec3(0.060, 0.061, 0.065) * (0.75 + 0.5 * grain.r) * (0.85 + 0.3 * wide.g), walk = vec3(0.30, 0.295, 0.28) * (0.8 + 0.4 * grain.g), yard = mix(vec3(0.20, 0.195, 0.185), vec3(0.29, 0.27, 0.24), street_hash(floor(q / PITCH) + 0.5)) * (0.75 + 0.5 * wide.r);
		// Markings: middle line, dashed lanes, crossings before each junction.
		float thin = 1.0 - smoothstep(0.25, 0.8, px), clear = step(ROAD + 5.0, cross_at);
		float line = (1.0 - smoothstep(0.10, 0.10 + soft, abs(across))) * clear;
		line = max(line, (1.0 - smoothstep(0.08, 0.08 + soft, abs(abs(across) - 4.6))) * step(0.5, fract(along / 9.0)) * clear);
		line = max(line, step(ROAD + 0.8, cross_at) * step(cross_at, ROAD + 3.8) * step(0.5, fract(across / 1.3)) * step(abs(across), ROAD - 0.6));
		asphalt = mix(asphalt, vec3(0.55, 0.54, 0.50), line * thin * 0.8);
		vec3 color = mix(asphalt, walk, smoothstep(ROAD - soft, ROAD + soft, near));
		float block = smoothstep(ROAD + 4.0 - soft, ROAD + 4.0 + soft, near);
		color = mix(color, yard, block);
		if (dist < 1800.0 && near < ROAD && cross_at > ROAD) {
			float way = across > 0.0 ? 1.0 : -1.0;
			vec4 car = cars(along, across, way * 2.4, name, way), other = cars(along, across, way * 6.6, name, way);
			car = car.a > 0.5 ? car : other;
			color = mix(color, car.rgb, car.a * (1.0 - smoothstep(1200.0, 1800.0, dist)));
			glow += (way > 0.0 ? vec3(1.6, 0.12, 0.05) : vec3(1.6, 1.4, 1.0)) * car.a * lamps * 0.5;
		}
		// Street lamps: a warm pool every 34 m on both sides.
		vec2 pool = vec2((fract(along / 34.0) - 0.5) * 34.0, abs(across) - 8.0);
		glow += vec3(1.0, 0.60, 0.27) * lamps * (0.55 * exp(-dot(pool, pool) / 60.0) + 0.05) * color * 9.0 * (1.0 - smoothstep(16.0, 34.0, near));
		float edge = 1.0 - smoothstep(r * 0.955, r * 0.99, sqrt(l2));
		return vec4(color, edge * mix(1.0, smoothstep(0.35, 0.65, paved), block));
	}
	return vec4(0.0);
}
