shader_type canvas_item;
render_mode blend_add;

// 环绕玩家的音量弧：在玩家外围画一段弧（默认在正左方、竖向 60°），
// 弧被分成 u_segments 段（4~6），每一段按自身位置取不同颜色（靛紫→苍蓝→青→翠→金→绯红），
// 当前音量从左端开始把弧点亮到对应位置。
// u_activity = 听到声音（弧整体变实），0 = 平时（很淡、几乎看不见）。
uniform float u_time = 0.0;
uniform float u_activity : hint_range(0.0, 1.0) = 0.0;
uniform float u_volume : hint_range(0.0, 1.0) = 0.0;
uniform float u_arc_center = 3.14159265;   // 弧度：0=右 90=上 180=左 270=下
uniform float u_arc_span = 1.04719755;     // 弧度：弧的张角（默认 60°）
uniform float u_segments : hint_range(4.0, 6.0) = 5.0;
uniform float u_threshold : hint_range(0.0, 1.0) = 0.30;   // 触发门槛（弧上的标记点位置）

const float KR_PI = 3.14159265359;
const float KR_TAU = 6.28318530718;

float kr_band(float d, float width) {
    float x = d / max(width, 0.0001);
    return exp(-x * x);
}

vec3 kr_stage_color(float t) {
    vec3 c0 = vec3(0.48, 0.36, 1.00);   // 靛紫
    vec3 c1 = vec3(0.25, 0.62, 1.00);   // 苍蓝
    vec3 c2 = vec3(0.18, 0.90, 0.86);   // 青
    vec3 c3 = vec3(0.55, 0.95, 0.55);   // 翠
    vec3 c4 = vec3(1.00, 0.84, 0.42);   // 金
    vec3 c5 = vec3(1.00, 0.42, 0.55);   // 绯红
    float x = clamp(t, 0.0, 1.0) * 5.0;
    vec3 c = mix(c0, c1, smoothstep(0.0, 1.0, x));
    c = mix(c, c2, smoothstep(1.0, 2.0, x));
    c = mix(c, c3, smoothstep(2.0, 3.0, x));
    c = mix(c, c4, smoothstep(3.0, 4.0, x));
    c = mix(c, c5, smoothstep(4.0, 5.0, x));
    return c;
}

void fragment() {
    // 以画布中心为圆心，y 朝上；不做地面压扁（围绕的是玩家身体，不是脚下光圈）。
    vec2 p = vec2(UV.x * 2.0 - 1.0, 1.0 - UV.y * 2.0);
    float r = length(p);
    float a = atan(p.y, p.x);

    float vol = clamp(u_volume, 0.0, 1.0);
    float act = clamp(u_activity, 0.0, 1.0);
    float span = max(u_arc_span, 0.05);
    float halfSpan = span * 0.5;
    float segs = clamp(round(u_segments), 4.0, 6.0);

    // 相对弧中心的角度（-pi..pi）。0 = 正上方不在环中心时的“正向”。
    float da = atan(sin(a - u_arc_center), cos(a - u_arc_center));
    float inside = step(-halfSpan, da) * step(da, halfSpan);
    float u01 = clamp((da + halfSpan) / span, 0.0, 1.0);

    // 分段与段间缝隙。
    float segPos = u01 * segs;
    float segIndex = floor(min(segPos, segs - 0.0001));
    vec3 segColor = kr_stage_color(segIndex / max(segs - 1.0, 1.0));
    float localT = fract(segPos);
    float gapMask = smoothstep(0.02, 0.10, localT) * (1.0 - smoothstep(0.90, 0.98, localT));
    float angMask = inside * gapMask * smoothstep(0.0, 0.015, u01) * (1.0 - smoothstep(0.985, 1.0, u01));

    float R = 0.86;
    float radial = kr_band(r - R, 0.012) + 0.36 * kr_band(r - R, 0.050);

    // 当前音量把弧从左端填到 u=vol 的位置。
    float fill = 1.0 - smoothstep(vol - 0.012, vol + 0.012, u01);

    vec3 idleCol = vec3(0.55, 0.48, 0.85);
    float idleGlow = 0.06 + 0.20 * act;                       // 平时很淡
    float litGlow = (0.55 + 0.75 * vol) * (0.35 + 0.65 * act); // 听到声音才亮

    vec3 energy = angMask * radial * ((1.0 - fill) * idleCol * idleGlow + fill * segColor * litGlow);

    // 音量端点的小亮点。
    float tipA = u_arc_center - halfSpan + vol * span;
    vec2 tipPos = R * vec2(cos(tipA), sin(tipA));
    float tip = kr_band(length(p - tipPos), 0.045) + 0.5 * kr_band(length(p - tipPos), 0.12);
    energy += tip * kr_stage_color(vol) * step(0.015, vol) * (0.45 + 0.55 * act);

    // 触发门槛的标记点：在弧上 u_threshold 处画一道亮色径向刻度（门槛以下不触发）。
    float thr = clamp(u_threshold, 0.0, 1.0);
    float thrAng = -halfSpan + thr * span;
    float thrW = 0.020;
    float thrLine = (1.0 - smoothstep(thrW, thrW + 0.012, abs(da - thrAng))) * step(0.001, thr) * step(thr, 0.999);
    float thrRadial = kr_band(r - R, 0.085) + 0.35 * kr_band(r - R, 0.13);
    vec3 thrCol = vec3(1.0, 0.93, 0.72);
    energy += thrLine * thrRadial * thrCol * (0.55 + 0.45 * act);
    // 门槛标记处的小菱形，方便一眼看到门槛在哪。
    vec2 thrPos = R * vec2(cos(u_arc_center - halfSpan + thr * span), sin(u_arc_center - halfSpan + thr * span));
    vec2 tp = (p - thrPos) * vec2(1.0, 1.0 / 0.82);
    float thrDiamond = abs(tp.x) * 1.2 + abs(tp.y);
    energy += (1.0 - smoothstep(0.035, 0.060, thrDiamond)) * thrCol * (0.55 + 0.45 * act) * step(0.001, thr) * step(thr, 0.999);

    // 画布边缘淡出，避免矩形边界。
    float edge = 1.0 - smoothstep(0.92, 1.0, max(abs(p.x), abs(p.y)));
    energy *= edge;

    vec3 light = 1.0 - exp(-max(energy, vec3(0.0)));
    COLOR = vec4(light, 1.0);
}
