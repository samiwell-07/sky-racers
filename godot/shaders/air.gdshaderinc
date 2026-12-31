// The air, shared by everything that is lit or fades into the distance. The values come from
// AirView.cs, which fills them for the current time of day.
uniform sampler2D air_table : filter_linear, repeat_disable;
uniform vec3 sun_dir = vec3(0.0, 1.0, 0.0);
uniform vec3 sun_light = vec3(3.0);
uniform vec3 sky_light = vec3(0.5);
// How many lamps are lit in windows and streets, 0..1.
uniform float lamps = 0.0;
// Share of light lost per meter at sea level, and the height over which the haze thins out.
uniform float haze_density = 0.00009;
const float HAZE_HEIGHT = 1500.0;

// R = height of the ground, G = height above which the sun is visible past the mountains.
uniform sampler2D shade_map : filter_linear, repeat_disable;
// xy = corner, z = width in meters (0 = no map yet).
uniform vec3 shade_area = vec3(0.0);

// Where the drawn world ends: everything fades into the haze before that.
uniform float view_limit = 24000.0;

// Color of the sky in a direction; below the horizon it stays the horizon's color.
vec3 air_color(vec3 dir) {
	float elevation = asin(clamp(dir.y, 0.0, 1.0));
	vec2 a = normalize(dir.xz + vec2(1e-5)), b = normalize(sun_dir.xz + vec2(1e-5));
	vec2 uv = vec2(acos(clamp(dot(a, b), -1.0, 1.0)) / PI, sqrt(elevation / (PI * 0.5)));
	const vec2 size = vec2(96.0, 64.0);
	return textureLod(air_table, (uv * (size - 1.0) + 0.5) / size, 0.0).rgb;
}

// How much of the view from `eye` to `pos` is hidden by haze (0..1).
float haze_amount(vec3 eye, vec3 pos) {
	vec3 ray = pos - eye;
	float len = length(ray), k = ray.y / HAZE_HEIGHT;
	float thin = abs(k) > 0.001 ? (1.0 - exp(-k)) / k : 1.0;
	float end = smoothstep(view_limit * 0.62, view_limit * 0.97, len);
	return 1.0 - exp(-haze_density * exp(-max(eye.y, 0.0) / HAZE_HEIGHT) * len * thin) * (1.0 - end * end);
}

// Haze color toward `pos`.
vec3 haze_color(vec3 eye, vec3 pos) {
	vec3 dir = normalize(pos - eye);
	// From high up you look through thin, blue air instead of the dust near the ground.
	dir.y = max(dir.y, 0.0) * 0.6 + 0.035 + 0.055 * smoothstep(1500.0, 11000.0, eye.y);
	return air_color(normalize(dir));
}

// The landing light of the jet: where it is and how strong, and where it points.
uniform vec4 lamp_at = vec4(0.0);
uniform vec3 lamp_dir = vec3(0.0, 0.0, -1.0);

vec3 landing_light(vec3 pos, vec3 n) {
	if (lamp_at.w <= 0.0) {
		return vec3(0.0);
	}
	vec3 way = pos - lamp_at.xyz;
	float d = length(way);
	way /= d;
	float beam = smoothstep(0.86, 0.985, dot(way, lamp_dir));
	return vec3(1.0, 0.95, 0.85) * beam * beam * lamp_at.w * clamp(dot(n, -way) * 2.5 + 0.12, 0.0, 1.0) / (1.0 + d * d * 0.0006);
}

// Clouds: the same noise and formula as clouds.gdshader, so shadows lie under their clouds.
uniform sampler2D cloud_map : filter_linear_mipmap, repeat_enable;
uniform float cloud_cover = 0.0;
// Meters per second; the clock does the rest, so that nothing has to be sent every frame.
uniform vec2 cloud_speed = vec2(0.0);

float cloud_shadow(vec3 pos) {
	if (cloud_cover < 0.02) {
		return 1.0;
	}
	vec2 p = pos.xz + sun_dir.xz / max(sun_dir.y, 0.12) * max(1500.0 - pos.y, 0.0);
	vec2 q = (p + cloud_speed * TIME) / 15000.0;
	float n = textureLod(cloud_map, q, 0.0).r * 0.62 + textureLod(cloud_map, q * 3.1 + 0.2, 1.0).g * 0.38;
	float c = smoothstep(1.0 - cloud_cover * 1.05, 1.0 - cloud_cover * 1.05 + 0.3, n + 0.12);
	return 1.0 - smoothstep(0.25, 0.95, c) * 0.72;
}

// 1 in sunlight, 0 in the shadow of a mountain or cloud.
float sun_visible(vec3 pos) {
	float clouds = cloud_shadow(pos);
	if (shade_area.z <= 0.0) {
		return clouds;
	}
	vec2 uv = (pos.xz - shade_area.xy) / shade_area.z;
	vec2 edge = smoothstep(vec2(0.0), vec2(0.03), uv) * smoothstep(vec2(0.0), vec2(0.03), 1.0 - uv);
	float limit = textureLod(shade_map, uv, 0.0).g;
	return mix(1.0, smoothstep(-14.0, 14.0, pos.y - limit + 6.0), edge.x * edge.y) * clouds;
}
