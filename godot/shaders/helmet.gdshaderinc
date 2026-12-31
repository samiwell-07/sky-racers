// In the air the helmet shows the world outside through the jet's own structure. Of the structure only
// every fourth pixel is drawn then: it marks the place, and post.gdshader fills the picture in from the
// other three. 0 = solid, 1 = seen through. Needs a vertex shader that sets in_shadow.
uniform float helmet = 0.0;

varying flat float in_shadow;

#define HELMET_WINDOW \
	if (helmet > 0.0 && in_shadow < 0.5) { \
		vec2 of_four = mod(floor(FRAGCOORD.xy), 2.0); \
		if (of_four.x + of_four.y > 0.5) { \
			discard; \
		} \
	}