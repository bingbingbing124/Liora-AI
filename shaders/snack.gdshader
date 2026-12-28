shader_type spatial;
render_mode unshaded, cull_disabled;

uniform sampler2D palette : source_color, filter_nearest;
uniform int bites = 0;
uniform bool melon = false;
varying vec3 local;

void vertex() {
    local = VERTEX;
}

void fragment() {
    if (melon) {
        // The slice's long axis is Y in Food Kit. Cut through both sides.
        vec2 p = vec2(local.y - .23805, dot(local.xz + vec2(-.023579, .137429), vec2(-.382683, .92388)));
        if ((bites & 1) != 0 && distance(p, vec2(-.06, 0.0)) < .057) discard;
        if ((bites & 2) != 0 && distance(p, vec2(.06, 0.0)) < .057) discard;
    } else if (bites != 0 && distance(local.xz, vec2(.015, -.061)) < .035) discard;
    ALBEDO = texture(palette, UV).rgb * (.78 + .22 * abs(NORMAL.z));
}
