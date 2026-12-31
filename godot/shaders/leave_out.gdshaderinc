// Merged far pieces leave out the cells around the camera, which are drawn in detail instead.
// xy = where the camera was when the detailed cells were chosen, z = how far they reach.
uniform vec3 leave_out = vec3(0.0, 0.0, -1.0);

float kept(vec3 root) {
	vec2 corner = floor(root.xz / 400.0) * 400.0;
	return step(leave_out.z, length(max(max(corner - leave_out.xy, leave_out.xy - corner - 400.0), vec2(0.0))));
}
