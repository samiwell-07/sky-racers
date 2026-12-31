shader_type spatial;
render_mode unshaded, fog_disabled, depth_draw_never, cull_disabled, shadows_disabled;

#include "air.gdshaderinc"

// The ring of vapor that a jet pushes off as it breaks through the speed of sound.
uniform sampler2D noise_map : filter_linear_mipmap, repeat_enable;
// 0 to 1.
uniform float age = 0.0;
uniform float sun_share = 1.0;

varying vec2 flat_at;

void vertex() {
	flat_at = VERTEX.xy;
}

void fragment() {
	float r = length(flat_at), a = atan(flat_at.y, flat_at.x) * 0.159155;
	float torn = texture(noise_map, vec2(a * 3.0, r * 0.35 - age * 0.3)).r * 0.6 + texture(noise_map, vec2(a * 9.0, r * 0.8 - age * 0.5)).g * 0.4;
	float band = smoothstep(0.62 + age * 0.22, 0.95, r) * smoothstep(1.0, 0.965, r);
	ALPHA = clamp(band * (torn * 1.7 - 0.25 - age * 0.5), 0.0, 1.0) * (1.0 - age) * 0.8;
	ALBEDO = sky_light * 0.9 + sun_light * sun_share * 0.42;
}