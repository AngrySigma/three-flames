shader_type canvas_item;

uniform float elapsed;
uniform vec2 clock_size;
uniform bool dawn;
varying vec2 point;

void vertex() {
    point = VERTEX - clock_size * 0.5;
}

void fragment() {
    // Work in label pixels. Font atlas coordinates are different for each glyph.
    if (dawn || point.y > 0.0) {
        float edge = sin(point.y * 0.42) * 2.4 + sin(point.y * 1.57) * 1.6;
        float wipe = mix(-62.0, 62.0, clamp((elapsed - 0.20) / 0.30, 0.0, 1.0));
        float nib = mix(-62.0, 62.0, clamp((elapsed - 0.52) / 0.40, 0.0, 1.0));
        float stroke = point.x + 0.26 * point.y + sin(point.y * 0.75);
        float erased = smoothstep(-3.0, 3.0, point.x + edge - wipe);
        float written = 1.0 - smoothstep(-1.0, 1.0, stroke - nib);
        COLOR.a *= elapsed < 0.52 ? erased : written;
    }
}
