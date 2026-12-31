// In the cockpit view the jet is drawn with the same trick as the cockpit itself (see cabin.gdshaderinc),
// so that its wings stay behind the cockpit's walls. 1 = as usual.
#include "helmet.gdshaderinc"
uniform float close_up = 1.0;

#define CLOSE_UP_POSITION \
	in_shadow = IN_SHADOW_PASS ? 1.0 : 0.0; \
	if (close_up != 1.0 && !IN_SHADOW_PASS) { \
		POSITION = PROJECTION_MATRIX * vec4((MODELVIEW_MATRIX * vec4(VERTEX, 1.0)).xyz * (helmet > 0.0 ? 0.5 : close_up), 1.0); \
	} else { \
		POSITION = PROJECTION_MATRIX * MODELVIEW_MATRIX * vec4(VERTEX, 1.0); \
	}