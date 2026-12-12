shader_type canvas_item;
render_mode unshaded;

// Rotates baked H3 cell boundaries in the vertex shader, so the globe is a
// continuous mesh instead of 41k independent flat hexagons. Adjacent cells
// share boundary vectors, which removes the gaps between them. Fragments on
// the far hemisphere are discarded, giving an exact orthographic limb.

uniform float yaw = 0.0;
uniform float pitch = 0.0;
uniform vec2 globe_center = vec2(0.0, 0.0);
uniform float globe_scale = 300.0;
uniform bool local_map = false;
uniform vec3 map_center;
uniform vec3 map_east;
uniform vec3 map_north;
uniform bool show_imagery = false;
uniform sampler2D surface_map : source_color, filter_linear_mipmap, repeat_enable;

varying vec3 sphere_point;
varying vec2 map_plane;
varying vec4 cell_color;
varying float front_z;

vec3 rotate_sphere(vec3 v) {
    float cos_yaw = cos(yaw);
    float sin_yaw = sin(yaw);
    float cos_pitch = cos(pitch);
    float sin_pitch = sin(pitch);

    // Same convention as MoonGlobe.Rotate: yaw about the polar axis, pitch
    // towards the camera, then invert screen X so west is left and east right.
    float x1 = v.x * cos_yaw + v.z * sin_yaw;
    float z1 = -v.x * sin_yaw + v.z * cos_yaw;
    float y = v.y * cos_pitch - z1 * sin_pitch;
    float z = v.y * sin_pitch + z1 * cos_pitch;
    return vec3(-x1, y, z);
}

void vertex() {
    // VERTEX carries sphere X/Y and UV.x carries sphere Z. Both are baked in
    // BodyWorld/RegionTileScoring-independent H3 coordinates, so every body
    // uses the same shader without per-body data or pipeline changes.
    vec3 unit = vec3(VERTEX.x, VERTEX.y, UV.x);
    sphere_point = unit;
    vec3 rotated = rotate_sphere(unit);
    if (local_map) {
        // Same gnomonic basis as LodProbe.Project. Keep the unrefined world
        // visible outside the bounded high-detail window.
        float depth = dot(unit, map_center);
        vec2 plane = vec2(dot(unit, map_east), dot(unit, map_north)) / max(0.2, depth);
        rotated = vec3(plane, depth);
    }

    VERTEX = globe_center + vec2(rotated.x, -rotated.y) * globe_scale;
    front_z = rotated.z;
    map_plane = rotated.xy;
    cell_color = COLOR;
}

void fragment() {
    if (front_z <= 0.0)
        discard;

    COLOR = cell_color;
    if (show_imagery) {
        // The orthographic mesh interpolates body-fixed Cartesian coordinates.
        // The local view instead inverts its gnomonic projection per pixel.
        vec3 p = normalize(local_map
            ? map_center + map_east * map_plane.x + map_north * map_plane.y
            : sphere_point);
        vec2 uv = vec2(atan(p.z, p.x) / TAU, 0.5 - asin(clamp(p.y, -1.0, 1.0)) / PI);
        float pole = 0.5 / float(textureSize(surface_map, 0).y);
        uv.y = clamp(uv.y, pole, 1.0 - pole);
        // Wrap longitude derivatives too, so the date line stays sharp.
        vec2 dx = dFdx(uv);
        vec2 dy = dFdy(uv);
        dx.x -= round(dx.x);
        dy.x -= round(dy.x);
        COLOR.rgb = textureGrad(surface_map, uv, dx, dy).rgb;
    }
}
