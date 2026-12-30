// Treetops seen from above, shared by the forest roof and by the ground beyond the last drawn tree.
// Needs air.gdshaderinc.

// RG = slope of the crown, B = its height (0 = gap between trees), A = a random value per tree.
uniform sampler2D crown_map : filter_linear_mipmap_anisotropic, repeat_enable;

vec3 crown_light(vec3 pos, vec3 n, float conifers, float dist, float lit) {
	vec4 a = texture(crown_map, pos.xz / 88.0), b = texture(crown_map, pos.zx / 271.0 + 0.31);
	// Trees blend into larger clumps before they would flicker.
	float fine = 1.0 - smoothstep(1500.0, 5000.0, dist);
	vec2 slope = (a.rg - 0.5) * 2.2 * fine + (b.rg - 0.5) * 0.9;
	float top = mix(0.6, a.b, fine) * (0.75 + 0.5 * b.b);
	vec3 m = normalize(n + vec3(slope.x, 0.0, slope.y));
	float kind = clamp(conifers + (a.a - 0.5) * 0.9, 0.0, 1.0);
	vec3 tone = mix(vec3(0.088, 0.125, 0.034), vec3(0.036, 0.066, 0.030), smoothstep(0.35, 0.65, kind)) * (0.72 + 0.56 * a.a);
	tone *= mix(0.22, 1.12, smoothstep(0.05, 0.75, top));
	return tone * (sky_light * (0.55 + 0.45 * m.y) + sun_light * lit * (0.05 + 0.95 * clamp(dot(m, sun_dir) * 0.85 + 0.15, 0.0, 1.0)));
}
