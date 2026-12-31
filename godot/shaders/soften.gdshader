shader_type canvas_item;
render_mode unshaded, blend_disabled;

// Averages each 4 x 4 block of the cloud picture. Its 16 pixels started their walk through the clouds
// at 16 different depths, so the average has no grain left. The result sits half a pixel off;
// post.gdshader takes that back.
uniform sampler2D picture : filter_linear, repeat_disable;

void fragment() {
	vec2 px = 1.0 / vec2(textureSize(picture, 0));
	COLOR = 0.25 * (textureLod(picture, UV + vec2(-0.5, -0.5) * px, 0.0) + textureLod(picture, UV + vec2(1.5, -0.5) * px, 0.0)
		+ textureLod(picture, UV + vec2(-0.5, 1.5) * px, 0.0) + textureLod(picture, UV + vec2(1.5, 1.5) * px, 0.0));
}