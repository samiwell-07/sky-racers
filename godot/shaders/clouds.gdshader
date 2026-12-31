shader_type canvas_item;
render_mode unshaded, blend_disabled;

// Volumetric clouds, drawn small and enlarged by post.gdshader. Output: R = sunlight reaching the
// cloud, G = light from around, B = how far away it is, A = how much it covers; RGB are multiplied by A.
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform sampler3D puff_map : filter_linear, repeat_enable;
uniform vec3 eye;
uniform mat3 facing;
// Half size of the view at distance 1.
uniform vec2 spread = vec2(1.0);
uniform vec3 sun_dir;
uniform float cover = 0.45;
uniform vec2 cloud_speed;
#define drift (cloud_speed * TIME)
uniform float bottom = 1250.0;
uniform float top = 2500.0;
uniform int steps = 26;

// How far clouds are drawn; it grows with height.
uniform float reach = 26000.0;

// How cloudy the sky is above a point; the same formula makes the shadows in air.gdshaderinc.
float cloudiness(vec2 p) {
	vec2 q = (p + drift) / 15000.0;
	float n = texture(noise_map, q).r * 0.62 + texture(noise_map, q * 3.1 + 0.2).g * 0.38;
	return smoothstep(1.0 - cover * 1.05, 1.0 - cover * 1.05 + 0.3, n + 0.12);
}

float density(vec3 p, bool fine) {
	float h = (p.y - bottom) / (top - bottom);
	if (h <= 0.0 || h >= 1.0) {
		return 0.0;
	}
	float c = cloudiness(p.xz);
	if (c <= 0.01) {
		return 0.0;
	}
	// Flat below, round on top; bigger clouds grow taller.
	float shape = smoothstep(0.0, 0.1, h) * (1.0 - smoothstep(0.25 + c * 0.3, 0.45 + c * 0.55, h));
	vec3 q = p + vec3(drift.x, 0.0, drift.y);
	float puff = texture(puff_map, q / 2100.0).r;
	float d = clamp(c * shape - (1.0 - puff) * 0.72, 0.0, 1.0);
	if (d > 0.0 && fine) {
		d = clamp(d - (1.0 - texture(puff_map, q / 430.0).r) * 0.26 * (1.0 - d), 0.0, 1.0);
	}
	return d;
}

void fragment() {
	vec2 at = vec2(UV.x * 2.0 - 1.0, 1.0 - UV.y * 2.0);
	vec3 dir = normalize(facing * vec3(at * spread, -1.0));
	float t0 = 0.0, t1 = reach;
	if (abs(dir.y) > 0.0001) {
		float a = (bottom - eye.y) / dir.y, b = (top - eye.y) / dir.y;
		t0 = max(min(a, b), 0.0);
		t1 = min(max(a, b), reach);
	} else if (eye.y < bottom || eye.y > top) {
		t1 = -1.0;
	}
	COLOR = vec4(0.0);
	if (t1 > t0 && t0 < reach && cover > 0.01) {
		// Each pixel of a 4 x 4 block starts at another depth; post.gdshader averages the block again.
		vec2 cell = mod(floor(FRAGCOORD.xy), 4.0), low = mod(cell, 2.0), high = floor(cell / 2.0);
		float jitter = (abs(low.x - low.y) * 8.0 + low.y * 4.0 + abs(high.x - high.y) * 2.0 + high.y + 0.5) / 16.0;
		float seen = 1.0, lit = 0.0, soft = 0.0, depth = 0.0, weight = 0.0;
		float toward = dot(dir, sun_dir);
		// Bright rims near the sun, a little light straight back.
		float phase = mix(0.55 / pow(1.36 - 1.2 * toward, 1.5) * 0.36, 0.42 / pow(1.09 + 0.6 * toward, 1.5), 0.45) + 0.28;
		float last = t0;
		for (int i = 0; i < steps; i++) {
			float f = (float(i) + jitter) / float(steps);
			// Short steps nearby, for flying through; long ones far away.
			float t = t0 + (t1 - t0) * f * mix(f, 1.0, clamp(t0 / 6000.0, 0.0, 0.85));
			float dt = t - last;
			last = t;
			vec3 p = eye + dir * t;
			float d = density(p, t < 9000.0);
			if (d <= 0.001) {
				continue;
			}
			// Light that gets through the cloud on its way from the sun.
			float shade = density(p + sun_dir * 130.0, false) * 1.0 + density(p + sun_dir * 380.0, false) * 1.6;
			float beam = exp(-shade * 2.1) * 0.8 + exp(-shade * 0.45) * 0.2;
			float powder = 1.0 - exp(-d * 9.0);
			float block = exp(-d * min(dt, 420.0) * 0.022);
			float part = seen * (1.0 - block);
			lit += part * beam * mix(powder, 1.0, 0.45) * phase;
			soft += part * mix(0.5, 1.0, (p.y - bottom) / (top - bottom));
			depth += part * t;
			weight += part;
			seen *= block;
			if (seen < 0.02) {
				break;
			}
		}
		float alpha = 1.0 - seen;
		if (alpha > 0.004) {
			float far = depth / weight;
			alpha *= 1.0 - smoothstep(reach * 0.55, reach * 0.95, far);
			COLOR = vec4(vec3(clamp(lit / weight * 0.5, 0.0, 1.0), soft / weight, sqrt(far / reach)) * alpha, alpha);
		}
	}
}
