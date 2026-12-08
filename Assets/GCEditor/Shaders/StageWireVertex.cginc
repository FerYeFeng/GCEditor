float4 StageClipPositionWithMatrices(float4 vertex, float4 wire, float4x4 modelView,
    float4x4 projection, float nearPlane, float2 screenSize)
{
    // Missing mesh attributes can supply a default w of one.
    if (abs(wire.w) < 1.5) return mul(projection, mul(modelView, vertex));

    float4 view = mul(modelView, vertex);
    float4 opposite = mul(modelView, float4(wire.xyz, 1));
    float nearZ = -nearPlane;
    // Clip the center line before dividing by w, including edges crossing the camera.
    if (view.z > nearZ && opposite.z > nearZ) return mul(projection, view);
    if (view.z > nearZ) view = lerp(view, opposite, (nearZ - view.z) / (opposite.z - view.z));
    else if (opposite.z > nearZ) opposite = lerp(opposite, view, (nearZ - opposite.z) / (view.z - opposite.z));
    float4 clip = mul(projection, view);
    float4 otherClip = mul(projection, opposite);
    float2 delta = (otherClip.xy / otherClip.w - clip.xy / clip.w) * screenSize;
    float2 side = float2(-delta.y, delta.x) * rsqrt(max(dot(delta, delta), 1e-8));
    clip.xy += side * (1.5 * sign(wire.w)) * clip.w / screenSize;
    return clip;
}
float4 StageClipPosition(float4 vertex, float4 wire)
{
    return StageClipPositionWithMatrices(vertex, wire, UNITY_MATRIX_MV, UNITY_MATRIX_P,
        _ProjectionParams.y, _ScreenParams.xy);
}
