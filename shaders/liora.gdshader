shader_type spatial;
#ifdef MASKED
render_mode unshaded, cull_disabled, depth_draw_always;
#else
render_mode unshaded, cull_disabled;
#endif

uniform sampler2D base_color : source_color, filter_linear_mipmap, repeat_enable, hint_default_white;
uniform bool use_vertex_color;
uniform float detail_bias;
uniform bool color_grade;

void fragment() {
    vec3 color = texture(base_color, UV, detail_bias).rgb;
    if (use_vertex_color) {
        color *= COLOR.rgb;
    }
    ALBEDO = color_grade ? color * 0.95 + vec3(0.025) : color;
#ifdef MASKED
    ALPHA = 1.0;
#endif
}
