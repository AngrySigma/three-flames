shader_type canvas_item;

uniform vec4 base_color : source_color;
uniform bool wood = true;

float grain_hash(vec2 p) {
	return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453);
}

float grain_noise(vec2 p) {
	vec2 cell = floor(p);
	vec2 blend = fract(p);
	blend = blend * blend * (3.0 - 2.0 * blend);
	return mix(
		mix(grain_hash(cell), grain_hash(cell + vec2(1.0, 0.0)), blend.x),
		mix(grain_hash(cell + vec2(0.0, 1.0)), grain_hash(cell + vec2(1.0)), blend.x),
		blend.y
	);
}

void fragment() {
	vec2 uv = UV;
	float mottling = grain_noise(uv * vec2(9.0, 13.0)) - 0.5;
	float edge = pow(max(abs(uv.x - 0.5), abs(uv.y - 0.5)) * 2.0, 3.0);
	float shade = mottling * 0.035 - edge * 0.06;
	if (wood) {
		float warp = (grain_noise(uv * vec2(3.0, 4.0)) - 0.5) * 4.0;
		float grain = grain_noise(vec2(uv.x * 105.0 + warp, uv.y * 3.5)) - 0.5;
		float board = grain_hash(vec2(floor(uv.x * 4.0), 2.0)) - 0.5;
		float seam = smoothstep(0.0, 0.012, min(fract(uv.x * 4.0), 1.0 - fract(uv.x * 4.0)));
		shade = mottling * 0.037 + grain * 0.026 + board * 0.024 - edge * 0.055 - (1.0 - seam) * 0.031;
	}
	COLOR = vec4(base_color.rgb + shade, base_color.a);
}
