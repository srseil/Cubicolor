// The 2D overlay: menus and text, as triangles in pixels sampling a single-channel coverage atlas. The same
// shader as Overlay.metal. One file for both stages, compiled to SPIR-V at build time with VERTEX_SHADER or
// FRAGMENT_SHADER defined.
#version 450

#ifdef VERTEX_SHADER

layout(push_constant, std430) uniform Viewport
{
    vec2 size;   // in pixels
} viewport;

layout(location = 0) in vec2 position;
layout(location = 1) in vec2 texCoord;
layout(location = 2) in vec4 color;

layout(location = 0) out vec2 outTexCoord;
layout(location = 1) out vec4 outColor;

void main()
{
    vec2 ndc = position / viewport.size * vec2(2.0, -2.0) + vec2(-1.0, 1.0);
    gl_Position = vec4(ndc, 0.0, 1.0);
    outTexCoord = texCoord;
    outColor = color;
}

#endif
#ifdef FRAGMENT_SHADER

layout(set = 0, binding = 1) uniform sampler2D atlas;

layout(location = 0) in vec2 inTexCoord;
layout(location = 1) in vec4 inColor;

layout(location = 0) out vec4 outColor;

void main()
{
    float coverage = texture(atlas, inTexCoord).r;
    outColor = vec4(inColor.rgb, inColor.a * coverage);
}

#endif
