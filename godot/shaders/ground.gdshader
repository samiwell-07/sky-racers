shader_type spatial;
// The sun is added here instead of in light(), which would draw all of the ground a second time.
render_mode unshaded, fog_disabled;

#include "air.gdshaderinc"
#include "crowns.gdshaderinc"

// Layers: 0 grass, 1 green, 2 rock, 3 cliff, 4 snow, 5 sand, 6 asphalt, 7 forest floor.
uniform sampler2DArray ground_color : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2DArray ground_detail : filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform float snow_line = 620.0;
// Rain: how wet everything is.
uniform float wet = 0.0;
uniform float view_distance = 4400.0;
#include "streets.gdshaderinc"

varying vec3 world_pos;
varying vec3 world_normal;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	world_normal = NORMAL;
}

// Average color of each layer (linear), and how dark its hollows are on average.
const vec4 AVERAGE[8] = {
	vec4(0.1706, 0.1234, 0.0271, 0.5354), vec4(0.0828, 0.0787, 0.0134, 0.9585), vec4(0.2323, 0.1458, 0.0840, 0.9150), vec4(0.1727, 0.1232, 0.0518, 0.7826),
	vec4(0.2594, 0.2598, 0.3157, 0.9702), vec4(0.2818, 0.2384, 0.1952, 0.7145), vec4(0.1118, 0.1106, 0.0980, 0.7205), vec4(0.2913, 0.2489, 0.1187, 0.4773)
};

// One layer seen from above; `bump` is added to the normal. Dividing by a very blurred copy removes
// the photo's own light and dark patches, which would show up as a grid. Far away (not `close`) the
// fine bumps and hollows are smaller than a pixel: their average does.
vec4 flat_layer(vec2 p, vec2 dx, vec2 dy, float layer, float scale, inout vec3 bump, float weight, bool close) {
	vec4 c = textureGrad(ground_color, vec3(p * scale, layer), dx * scale, dy * scale), average = AVERAGE[int(layer)];
	vec3 local = textureLod(ground_color, vec3(p * scale, layer), 6.5).rgb;
	c.rgb *= mix(vec3(1.0), average.rgb / max(local, vec3(0.01)), 0.85);
	if (!close) {
		return vec4(c.rgb * mix(0.55, 1.0, average.w), c.a) * weight;
	}
	vec4 d = textureGrad(ground_detail, vec3(p * scale, layer), dx * scale, dy * scale);
	bump += vec3(d.x - 0.5, 0.0, 0.5 - d.y) * 2.0 * weight;
	return vec4(c.rgb * mix(0.55, 1.0, d.w), c.a) * weight;
}

// A layer projected from whichever sides face the surface, so neither cliffs nor high plains stretch.
vec4 steep_layer(vec3 p, vec3 dx, vec3 dy, vec3 n, float layer, float scale, inout vec3 bump, float weight, bool close) {
	if (!close) {
		// The one side that faces the surface most.
		vec3 a = abs(n);
		vec2 q = a.y > max(a.x, a.z) ? p.xz : (a.x > a.z ? vec2(p.z, -p.y) : vec2(p.x, -p.y)), qx = a.y > max(a.x, a.z) ? dx.xz : (a.x > a.z ? dx.zy : dx.xy), qy = a.y > max(a.x, a.z) ? dy.xz : (a.x > a.z ? dy.zy : dy.xy);
		// The same photo twice, turned and at another size: together they never repeat in sight.
		const mat2 TURN = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
		vec4 c = textureGrad(ground_color, vec3(q * scale, layer), qx * scale, qy * scale), d = textureGrad(ground_color, vec3(TURN * q * scale * 0.31, layer), TURN * qx * scale * 0.31, TURN * qy * scale * 0.31);
		c = mix(c, d, 0.5);
		c.rgb = AVERAGE[int(layer)].rgb + (c.rgb - AVERAGE[int(layer)].rgb) * 1.35;
		// The small shadows between stones are too fine to be seen from here, but they still make the whole darker.
		return vec4(max(c.rgb, vec3(0.0)) * mix(0.4, 1.0, AVERAGE[int(layer)].w) * 0.78, c.a) * weight;
	}
	vec3 w = pow(abs(n), vec3(7.0));
	// Sides that hardly count are left out: each one costs two lookups.
	w = max(w / (w.x + w.y + w.z) - 0.17, vec3(0.0));
	w /= w.x + w.y + w.z;
	vec4 total = vec4(0.0);
	// Takes out the photo's own large patches, as in flat_layer.
	vec2 q = w.y > 0.5 ? p.xz : (w.x > w.z ? vec2(p.z, -p.y) : vec2(p.x, -p.y));
	vec3 even = mix(vec3(1.0), AVERAGE[int(layer)].rgb / max(textureLod(ground_color, vec3(q * scale, layer), 6.0).rgb, vec3(0.02)), 0.5);
	if (w.x > 0.0) {
		vec4 c = textureGrad(ground_color, vec3(p.z * scale, -p.y * scale, layer), dx.zy * scale, dy.zy * scale);
		vec4 d = textureGrad(ground_detail, vec3(p.z * scale, -p.y * scale, layer), dx.zy * scale, dy.zy * scale);
		total += vec4(c.rgb * mix(0.4, 1.0, d.w), c.a) * w.x;
		bump += vec3(0.0, d.y - 0.5, d.x - 0.5) * 2.0 * weight * w.x;
	}
	if (w.z > 0.0) {
		vec4 c = textureGrad(ground_color, vec3(p.x * scale, -p.y * scale, layer), dx.xy * scale, dy.xy * scale);
		vec4 d = textureGrad(ground_detail, vec3(p.x * scale, -p.y * scale, layer), dx.xy * scale, dy.xy * scale);
		total += vec4(c.rgb * mix(0.4, 1.0, d.w), c.a) * w.z;
		bump += vec3(d.x - 0.5, d.y - 0.5, 0.0) * 2.0 * weight * w.z;
	}
	if (w.y > 0.0) {
		vec4 c = textureGrad(ground_color, vec3(p.xz * scale, layer), dx.xz * scale, dy.xz * scale);
		vec4 d = textureGrad(ground_detail, vec3(p.xz * scale, layer), dx.xz * scale, dy.xz * scale);
		total += vec4(c.rgb * mix(0.4, 1.0, d.w), c.a) * w.y;
		bump += vec3(d.x - 0.5, 0.0, 0.5 - d.y) * 2.0 * weight * w.y;
	}
	// A second look at another size and angle hides that the photo repeats.
	const mat2 TURN = mat2(vec2(0.8, 0.6), vec2(-0.6, 0.8));
	vec3 other = textureLod(ground_color, vec3(TURN * q * scale * 0.27, layer), 1.5).rgb;
	total.rgb *= even * clamp(dot(other, vec3(0.35, 0.45, 0.2)) / dot(AVERAGE[int(layer)].rgb, vec3(0.35, 0.45, 0.2)), 0.35, 2.0);
	return total * weight;
}
void fragment() {
	// Edge smoothing can read values from just outside a triangle: keep them in range.
	vec4 info = clamp(COLOR, 0.0, 1.0);
	vec3 n = normalize(world_normal);
	vec3 dx = dFdx(world_pos), dy = dFdy(world_pos);
	float dist = length(world_pos - CAMERA_POSITION_WORLD);
	vec4 big = texture(noise_map, world_pos.xz / 2600.0), mid = texture(noise_map, world_pos.xz / 410.0);
	float patches = big.r * 0.6 + mid.g * 0.4;
	float slope = 1.0 - n.y;
	float hollow = 0.5 - info.b;

	// Far away, larger photos hide the repetition.
	float far = smoothstep(500.0, 2600.0, dist);
	float zoom = mix(1.0, 0.27, step(0.5, far + (mid.b - 0.5) * 0.6));
	// Up close, smaller photos: stones and tufts get their real size.
	if (dist < 900.0) {
		zoom = mix(2.3, zoom, step(0.5, smoothstep(180.0, 620.0, dist) + (mid.b - 0.5) * 0.6));
	}

	bool close = dist < 700.0 + mid.b * 500.0;

	float steep = smoothstep(0.23, 0.41, slope + (mid.r - 0.5) * 0.16 + (big.g - 0.5) * 0.06);
	steep = max(steep, smoothstep(snow_line - 220.0, snow_line, world_pos.y + (patches - 0.5) * 260.0) * 0.75);
	float snow = smoothstep(snow_line - 40.0, snow_line + 130.0, world_pos.y + (patches - 0.5) * 240.0 + hollow * 380.0);
	snow *= 1.0 - smoothstep(0.34, 0.58, slope - hollow * 0.25);
	float sand = clamp(info.g * 2.0 - 1.0, 0.0, 1.0), woods = clamp(1.0 - info.g * 2.0, 0.0, 1.0);
	float paved = clamp(info.r, 0.0, 1.0);

	vec3 bump = vec3(0.0);
	vec4 col = vec4(0.0);
	float soft = (1.0 - steep) * (1.0 - snow) * (1.0 - sand) * (1.0 - paved);
	if (soft > 0.03) {
		float green = smoothstep(0.38, 0.6, patches + (mid.a - 0.5) * 0.4);
		green = green < 0.06 ? 0.0 : (green > 0.94 ? 1.0 : green);
		float high = smoothstep(180.0, 480.0, world_pos.y);
		if (green < 0.94) {
			col += flat_layer(world_pos.xz, dx.xz, dy.xz, 0.0, zoom / 34.0, bump, soft * (1.0 - green), close) * vec4(mix(vec3(0.92, 1.02, 0.95), vec3(0.98, 0.9, 0.86), high), 1.0);
		}
		if (green > 0.06) {
			col += flat_layer(world_pos.xz, dx.xz, dy.xz, 1.0, zoom / 46.0, bump, soft * green, close) * vec4(mix(vec3(1.12, 1.2, 1.05), vec3(1.15, 0.98, 0.85), high), 1.0);
		}
		// Needles and old leaves under the trees.
		if (woods > 0.02 && dist < view_distance) {
			vec3 ignored = vec3(0.0);
			col.rgb = mix(col.rgb, flat_layer(world_pos.xz, dx.xz, dy.xz, 7.0, 1.0 / 17.0, ignored, soft, close).rgb * 0.7, woods);
		}
		// The photos are greener than grass seen from a jet.
		col.rgb = mix(col.rgb, vec3(dot(col.rgb, vec3(0.3, 0.55, 0.15))) * vec3(0.98, 1.0, 0.86), 0.36);
		// Damp, darker ground beside water.
		col.rgb *= mix(0.72, 1.0, smoothstep(0.0, 0.12, info.a));
	}
	float stone = steep * (1.0 - snow) * (1.0 - paved);
	if (stone > 0.03) {
		// Mossy cliffs low down, bare grey rock higher up.
		float bare = clamp(smoothstep(140.0, 460.0, world_pos.y + (patches - 0.5) * 300.0) + smoothstep(0.5, 0.75, slope), 0.0, 1.0);
		bare = bare < 0.07 ? 0.0 : (bare > 0.93 ? 1.0 : bare);
		if (bare < 0.93) {
			vec4 r = steep_layer(world_pos, dx, dy, n, 3.0, zoom / 58.0, bump, stone * (1.0 - bare), close);
			// Grey stone with moss and grass wherever roots find a hold.
			float moss = smoothstep(0.40, 0.60, mid.r * 0.55 + mid.a * 0.25 + big.b * 0.2 + n.y * 0.12);
			col += vec4(mix(r.rgb, vec3(dot(r.rgb, vec3(0.3, 0.55, 0.15))) * mix(vec3(1.12, 1.09, 1.03), vec3(0.84, 1.00, 0.46), moss), 0.78), r.a);
		}
		if (bare > 0.07) {
			vec4 r = steep_layer(world_pos, dx, dy, n, 2.0, zoom / 62.0, bump, stone * bare, close);
			float grey = dot(r.rgb, vec3(0.35, 0.45, 0.2));
			vec3 tint = mix(vec3(0.88, 0.94, 1.02), vec3(1.05, 0.98, 0.9), mid.g);
			// Faint layers in the rock.
			float band = texture(noise_map, vec2(world_pos.y / 95.0 + mid.r * 0.25, big.b * 0.2)).r;
			col += vec4(mix(r.rgb, vec3(grey) * tint, 0.72) * mix(0.72, 1.18, band), r.a);
		}
	}
	if (snow > 0.01) {
		float weight = snow * (1.0 - paved);
		vec4 s = flat_layer(world_pos.xz, dx.xz, dy.xz, 4.0, zoom / 80.0, bump, weight, close);
		col += vec4(mix(s.rgb, vec3(0.86, 0.9, 0.96) * weight, 0.78), s.a);
	}
	float beach = sand * (1.0 - steep) * (1.0 - snow) * (1.0 - paved);
	if (beach > 0.01) {
		vec4 s = flat_layer(world_pos.xz, dx.xz, dy.xz, 5.0, zoom / 16.0, bump, beach, close);
		col += s * vec4(vec3(1.05, 1.0, 0.9) * mix(0.55, 1.1, smoothstep(0.02, 0.09, info.a)), 1.0);
	}
	if (paved > 0.01) {
		col += flat_layer(world_pos.xz, dx.xz, dy.xz, 6.0, 1.0 / 11.0, bump, paved, close) * vec4(vec3(0.72), 1.0);
	}
	vec3 albedo = col.rgb * mix(0.82, 1.16, big.a) * mix(0.9, 1.1, mid.r);

	// The photos' bumps fade out before they turn into noise.
	n = normalize(n + bump * mix(0.95, 0.35, smoothstep(300.0, 2500.0, dist)));
	float lit = sun_visible(world_pos);

	float open = clamp(0.35 + info.b * 1.1, 0.0, 1.0);
	// Sunlit ground lights up what is around it, also across a valley.
	vec3 bounce = sun_light * (max(sun_dir.y, 0.0) * 0.09 * lit + 0.022);
	vec3 light = sky_light * (0.55 + 0.45 * n.y) * open + bounce * (1.0 - n.y * 0.5) + sun_light * clamp(dot(n, sun_dir), 0.0, 1.0) * lit;
	light += landing_light(world_pos, n);
	vec3 glow = vec3(0.0);
	vec4 town = city_ground(world_pos, dist, paved, glow);
	albedo = mix(albedo, town.rgb, town.a);
	// Streets between towers see little sky.
	light = mix(light, light * vec3(0.80, 0.81, 0.84), town.a);
	vec3 pools = vec3(0.0);
	if (wet > 0.0) {
		// Water fills the pores and makes the ground darker; where it is flat and hard it lies in puddles.
		albedo *= mix(1.0, 0.62, wet * (1.0 - snow));
		float hard = max(paved, town.a) * wet;
		if (hard > 0.02 && dist < 6000.0) {
			vec3 v = (CAMERA_POSITION_WORLD - world_pos) / dist, up = normalize(vec3(0.0, 1.0, 0.0) + (n - normalize(world_normal)) * 0.12);
			float pool = 0.45 + 0.55 * smoothstep(0.42, 0.60, mid.a * 0.6 + big.g * 0.4), rim = 0.03 + 0.97 * pow(1.0 - clamp(dot(up, v), 0.0, 1.0), 5.0);
			vec3 r = reflect(-v, up);
			pools = (air_color(normalize(vec3(r.x, abs(r.y) + 0.02, r.z))) * rim + sun_light * lit * pow(max(dot(r, sun_dir), 0.0), 90.0) * 0.6) * hard * pool;
		}
	}
	vec3 seen = albedo * mix(light, light * 0.5, woods * (1.0 - smoothstep(300.0, 900.0, dist))) + glow * town.a + pools;
	// Beyond the last tree that is drawn, the forest is part of the ground.
	float roof = smoothstep(0.12, 0.5, woods) * smoothstep(view_distance * 0.84, view_distance * 0.97, dist);
	if (roof > 0.0) {
		seen = mix(seen, crown_light(world_pos, normalize(world_normal), clamp(0.42 + 0.5 * smoothstep(80.0, 320.0, world_pos.y), 0.0, 1.0), dist, lit), roof);
	}
	ALBEDO = mix(seen, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}
