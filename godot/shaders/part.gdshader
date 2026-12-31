shader_type spatial;
render_mode ambient_light_disabled;

#include "gloss.gdshaderinc"
#include "close_up.gdshaderinc"

// A plain part of a jet or cockpit: rubber, dark metal, plastic, cloth. The vertex color tints it (0 to 10, see MeshWriter.WideColors).
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
uniform vec3 tint : source_color = vec3(0.2);
uniform float metal = 0.0;
uniform float rough = 0.6;
// Uneven color and shine; `grain` is how fine the pattern is.
uniform float worn = 0.5;
uniform float grain = 0.6;
uniform vec3 glow = vec3(0.0);
uniform vec2 flex = vec2(0.0);

varying vec3 local;
varying vec3 world_pos;

void vertex() {
	local = VERTEX;
	VERTEX.y += flex.x * VERTEX.x * VERTEX.x * flex.y;
	world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
	CLOSE_UP_POSITION
}

void fragment() {
	HELMET_WINDOW
	vec4 a = texture(noise_map, local.xz * grain + local.y * grain * 0.7), b = texture(noise_map, local.yz * grain * 4.3 + local.x * grain * 2.1);
	vec3 albedo = tint * COLOR.rgb * COLOR.rgb * 10.0 * mix(1.0, 0.7 + a.r * 0.6, worn) * mix(1.0, 0.86 + b.g * 0.28, worn);
	float r = clamp(rough + (a.g - 0.5) * 0.35 * worn + (b.r - 0.5) * 0.15 * worn, 0.05, 1.0);
	vec3 n = normalize((INV_VIEW_MATRIX * vec4(NORMAL, 0.0)).xyz), view = normalize(CAMERA_POSITION_WORLD - world_pos);
	gloss_color = albedo;
	gloss_metal = metal;
	gloss_rough = r;
	ALBEDO = albedo;
	SPECULAR = 0.0;
	ROUGHNESS = r;
	EMISSION = soft_light(albedo, metal, r, n, view, COLOR.a) + glow;
	FOG = vec4(haze_color(CAMERA_POSITION_WORLD, world_pos), haze_amount(CAMERA_POSITION_WORLD, world_pos));
}

void light() {
	sun_on(NORMAL, LIGHT, VIEW, LIGHT_COLOR * ATTENUATION * sun_share, DIFFUSE_LIGHT, SPECULAR_LIGHT);
}
