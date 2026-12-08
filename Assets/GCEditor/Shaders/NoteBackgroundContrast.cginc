// Compare the drawn Note with the stage at the same pixel.
sampler2D _NoteBackground;
float _NoteBackgroundReady;

half3 ApplyNoteBackgroundContrast(half3 note, float4 screenPosition)
{
    half3 background = tex2Dproj(_NoteBackground, UNITY_PROJ_COORD(screenPosition)).rgb;
    half difference = length(note - background);
    half collision = 1 - smoothstep(.16, .35, difference);
    half luminance = dot(background, half3(.2126, .7152, .0722));
    half opposite = luminance >= .36 ? .025 : .98;
    return lerp(note, opposite.xxx, collision * _NoteBackgroundReady);
}
