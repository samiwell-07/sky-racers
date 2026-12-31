shader_type spatial;
render_mode unshaded, fog_disabled, depth_draw_never, cull_disabled, shadows_disabled;

#include "air.gdshaderinc"

// Foam behind a ship. UV.x runs across (0 = middle, 1 = outer edge), UV.y back from the bow.
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform float now = 0.0;

varying vec3 world_pos;

void vertex() {
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	// Pulled toward the eye, so that waves do not cut through it.
	vec3 v = (MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz;
	POSITION = PROJECTION_MATRIX * vec4(v, 1.0);
	POSITION.z = (PROJECTION_MATRIX * vec4(v * (1.0 - min(0.05, 5.0 / max(length(v), 1.0))), 1.0)).z / max((PROJECTION_MATRIX * vec4(v * (1.0 - min(0.05, 5.0 / max(length(v), 1.0))), 1.0)).w, 0.001) * POSITION.w;
}

void fragment() {
	float x = abs(UV.x), n = texture(noise_map, world_pos.xz / 27.0).r * 0.6 + texture(noise_map, world_pos.xz / 9.0 + now * 0.01).g * 0.4;
	float arms = smoothstep(0.55, 0.86, x) * smoothstep(1.0, 0.92, x) * (1.0 - UV.y), churn = smoothstep(0.34, 0.08, x) * (1.0 - UV.y * 0.8);
	float foam = clamp((arms * 0.9 + churn) * smoothstep(0.30, 0.66, n + 0.12 * (1.0 - UV.y)), 0.0, 1.0) * smoothstep(1.0, 0.8, UV.y);
	float haze = haze_amount(CAMERA_POSITION_WORLD, world_pos);
	ALBEDO = mix(vec3(0.75) * (sky_light + sun_light * max(sun_dir.y, 0.0) * 0.6 * cloud_shadow(world_pos)), haze_color(CAMERA_POSITION_WORLD, world_pos), haze);
	ALPHA = foam * 0.85;
}