// The board, the cube and the exit's stack: lit rounded boxes with their surface patterns. Colours are linear;
// the render target is sRGB, so blending happens in linear light. The same shader as Scene.metal, line for line.
// One file for both stages, compiled to SPIR-V at build time with VERTEX_SHADER or FRAGMENT_SHADER defined.
#version 450

const float PI = 3.14159265;

layout(set = 0, binding = 0, std140) uniform Frame
{
    mat4 viewProjection;
    vec4 lightDirection;   // xyz: towards the light
    vec4 ambient;
    vec4 diffuse;
    vec4 viewDirection;    // xyz: the way the camera looks
    vec4 specular;         // x: strength, y: shininess
} frame;

layout(push_constant, std430) uniform Draw
{
    mat4 model;
    vec4 color;            // rgb, and the opacity of the whole mesh
    vec4 accent;
    vec4 pattern;          // x: Surface, y: spread, z: drained
    vec4 paintUp;          // xyz: away from the face the paint starts at, in the mesh's own space
    vec4 drainUp;          // xyz: away from the face the paint drains into
} draw;

#ifdef VERTEX_SHADER

layout(location = 0) in vec3 position;
layout(location = 1) in vec3 normal;

layout(location = 0) out vec3 outNormal;
layout(location = 1) out vec3 outLocal;
layout(location = 2) out vec3 outLocalNormal;

// Invariant: the depth pass and the colour pass of a translucent mesh must reach exactly the same depth.
invariant gl_Position;

void main()
{
    vec4 world = draw.model * vec4(position, 1.0);
    gl_Position = frame.viewProjection * world;
    outNormal = (draw.model * vec4(normal, 0.0)).xyz;
    outLocal = position;
    outLocalNormal = normal;
}

#endif
#ifdef FRAGMENT_SHADER

layout(location = 0) in vec3 inNormal;
layout(location = 1) in vec3 inLocal;
layout(location = 2) in vec3 inLocalNormal;

layout(location = 0) out vec4 outColor;

// Signed distance to a rectangle of half-size `half_size` with corners rounded by `radius`.
float rounded_box(vec2 p, vec2 half_size, float radius)
{
    vec2 q = abs(p) - half_size + radius;
    return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - radius;
}

// How much of a pixel lies inside a shape, from its signed distance: a one-pixel smooth edge.
float coverage(float distance)
{
    float width = max(fwidth(distance), 1e-5);
    return clamp(0.5 - distance / width, 0.0, 1.0);
}

// The paint's front: how far along the surface a point is from the face the paint starts at (see Scene.metal).
float paint_reach(vec3 position, vec3 normal, vec3 up)
{
    vec3 a = abs(up.y) > 0.5 ? vec3(1, 0, 0) : vec3(0, 1, 0);
    vec3 b = cross(up, a);
    vec3 p = vec3(dot(position, a), dot(position, up), dot(position, b));
    vec3 n = vec3(dot(normal, a), dot(normal, up), dot(normal, b));
    if (n.y < -0.7) return -0.05;

    float girth;
    float height;
    bool far = n.y > 0.7;
    if (far)
    {
        vec2 a4 = pow(abs(p.xz), vec2(4.0));
        height = 1.0 + max(0.0, 0.5 - pow(a4.x + a4.y, 0.25));
        girth = atan(p.z, p.x) / (2.0 * PI) * 4.0;
    }
    else
    {
        height = p.y + 0.5;
        if (abs(n.x) > abs(n.z)) girth = (n.x > 0 ? 0.0 : 2.0) + (n.x > 0 ? p.z : -p.z) + 0.5;
        else girth = (n.z > 0 ? 1.0 : 3.0) + (n.z > 0 ? -p.x : p.x) + 0.5;
    }
    float slow = 0.06 * sin(girth * 2.0 * PI * 2.0 + 0.7);
    float quick = 0.04 * sin(girth * 2.0 * PI * 5.0 + 2.1) * (1.0 - smoothstep(0.95, 1.1, height));
    float left = far ? clamp((1.5 - height) * 2.0, 0.0, 1.0) : 1.0;
    float tongues = (slow + quick) * smoothstep(0.0, 0.3, height) * left * left;
    return height + tongues;
}

void main()
{
    vec3 base = draw.color.rgb;
    int surface = int(draw.pattern.x);
    // Every coverage is worked out before anything branches per pixel: fwidth needs its neighbours to have run
    // the same code.
    vec2 p = inLocal.xz;
    float plus = coverage(min(rounded_box(p, vec2(0.27, 0.095), 0.095), rounded_box(p, vec2(0.095, 0.27), 0.095)));
    float square = coverage(rounded_box(p, vec2(0.36, 0.36), 0.07));
    float reach = paint_reach(inLocal, inLocalNormal, draw.paintUp.xyz);
    float spread = coverage(reach - draw.pattern.y * 1.65);
    float remaining = 1.0 - draw.pattern.z;
    float kept = coverage(paint_reach(inLocal, inLocalNormal, draw.drainUp.xyz) - remaining * 1.65);
    float top = inLocalNormal.y > 0.7 ? 1.0 : 0.0;

    float painted = (draw.pattern.y > 0.0 ? spread : 0.0) * (remaining > 0.0 ? kept : 0.0);
    float amount = surface == 1 ? plus * top : surface == 2 ? square * top : surface == 3 ? painted : 0.0;
    base = mix(base, draw.accent.rgb, amount * draw.accent.a);

    vec3 n = normalize(inNormal);
    vec3 l = normalize(frame.lightDirection.xyz);
    vec3 v = -normalize(frame.viewDirection.xyz);
    float lambert = max(dot(n, l), 0.0);
    vec3 h = normalize(l + v);
    float highlight = pow(max(dot(n, h), 0.0), frame.specular.y) * frame.specular.x;
    vec3 lit = base * (frame.ambient.rgb + frame.diffuse.rgb * lambert) + highlight;
    outColor = vec4(lit, draw.color.a);
}

#endif
