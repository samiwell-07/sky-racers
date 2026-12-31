shader_type spatial;
render_mode unshaded, fog_disabled;

#include "air.gdshaderinc"
#include "crowns.gdshaderinc"

// The closed roof of a forest. Far away it stands in for thousands of trees; nearby it sinks into
// the ground, which is painted as a dark forest floor there.
// COLOR = how closed the forest is, share of conifers, height of the trees.
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform float view_distance = 4400.0;

varying vec3 world_pos;
varying vec3 ground_normal;
varying float far;
varying float lit;

void vertex() {
	vec3 root = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	float dist = length(root - CAMERA_POSITION_WORLD), cover = smoothstep(0.12, 0.6, COLOR.r), tall = COLOR.b * mix(27.0, 34.0, COLOR.g);
	far = smoothstep(300.0, 700.0, dist);
	float bump = textureLod(noise_map, root.xz / 170.0, 0.0).r - 0.45;
	float lift = tall * (mix(0.34, 0.80, far) + bump * mix(0.1, 0.42, far));
	// Its corners are 40 m apart: close by it would stick out of every slope.
	VERTEX.y += mix(-9.0, lift, cover * smoothstep(0.0, 0.55, far)) * (1.0 - smoothstep(view_distance * 0.86, view_distance * 0.99, dist));
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	ground_normal = NORMAL;
	lit = sun_visible(world_pos + vec3(0.0, 10.0, 0.0));
}

void fragment() {
	float dist = length(world_pos - CAMERA_POSITION_WORLD);
	vec3 color = crown_light(world_pos, normalize(ground_normal), COLOR.g, dist, lit);
	color *= mix(0.30, 1.0, far);
	ALBEDO = mix(color, haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}
