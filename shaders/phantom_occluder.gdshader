shader_type spatial;
render_mode unshaded, cull_disabled, depth_draw_always, shadows_disabled, fog_disabled;

// Render priority -10 is set on the ShaderMaterial. All distances are
// physical pixels on the complete, unclipped DWM frame.
uniform vec2 size_px;
uniform float radius_px;
uniform vec2 left_contact;
uniform vec2 right_contact;
uniform float contact_px;

void fragment() {
    vec2 p = UV * size_px;
    float r = min(radius_px, 0.5 * min(size_px.x, size_px.y));
    vec2 q = abs(p - size_px * 0.5) - size_px * 0.5 + vec2(r);
    float sdf = length(max(q, vec2(0.0))) + min(max(q.x, q.y), 0.0) - r;
    if (sdf > 0.0) {
        discard;
    }
    ALBEDO = vec3(0.0);
    ALPHA = 0.0;
    if (contact_px > 0.0) {
        vec2 offset = vec2(0.0, contact_px * 0.40);
        float d = min(length(p - left_contact - offset), length(p - right_contact - offset));
        ALPHA = 0.22 * (1.0 - smoothstep(0.0, contact_px, d));
    }
}
