shader_type canvas_item;
render_mode blend_add;

// 源自网页版 AI 生成的 KakaRitual_AzureSigil.html（WebGL2 片元着色器），按 Godot 4 canvas_item 语法改写。
// 约定：u_progress 0→1 走完 1 秒；u_volume 0→1 是这一声的音量；u_intensity 1 为默认强度；u_color 主色。
uniform float u_progress : hint_range(0.0, 1.0) = 0.0;
uniform float u_intensity : hint_range(0.0, 2.0) = 1.0;
uniform vec4 u_color = vec4(0.690, 0.565, 0.980, 1.0);
uniform float u_volume : hint_range(0.0, 1.0) = 0.65;
uniform vec2 u_resolution = vec2(512.0, 512.0);

const float KR_PI = 3.14159265359;
const float KR_TAU = 6.28318530718;

float kr_hash(vec2 p) {
    return fract(sin(dot(p, vec2(127.1, 311.7))) * 43758.5453123);
}
float kr_noise(vec2 p) {
    vec2 i = floor(p);
    vec2 f = fract(p);
    f = f*f*(3.0-2.0*f);
    return mix(mix(kr_hash(i),kr_hash(i+vec2(1.0,0.0)),f.x),
               mix(kr_hash(i+vec2(0.0,1.0)),kr_hash(i+vec2(1.0,1.0)),f.x),f.y);
}
float kr_fbm(vec2 p) {
    float s = 0.0;
    float w = 0.5;
    for (int i = 0; i < 3; i++) {
        s += w * kr_noise(p);
        p = p*2.03 + vec2(19.2,7.1);
        w *= 0.5;
    }
    return s;
}
float kr_band(float d, float width) {
    float x = d / max(width,0.0001);
    return exp(-x*x);
}
float kr_stroke(float d, float width) {
    return 1.0-smoothstep(width,width+0.004,abs(d));
}
float kr_segment(vec2 p, vec2 a, vec2 b) {
    vec2 v = b-a;
    float h = clamp(dot(p-a,v)/max(dot(v,v),0.00001),0.0,1.0);
    return length(p-a-v*h);
}

void fragment() {
    // Godot 画布 UV 原点在左上；换成中心为原点、y 朝上、按短边做比例校正。
    vec2 p = vec2(UV.x * 2.0 - 1.0, 1.0 - UV.y * 2.0) * u_resolution / min(u_resolution.x, u_resolution.y);
    // Ground plane is vertically compressed to 55 percent.
    vec2 g = vec2(p.x, p.y / 0.55);
    float r = length(g);
    float a = atan(g.y, g.x + 0.000001);
    vec2 dir = vec2(cos(a), sin(a));
    float t = clamp(u_progress, 0.0, 1.0);
    float time = t;
    float vol = clamp(u_volume, 0.0, 1.0);
    float power = max(u_intensity, 0.0);
    float size = mix(0.89, 1.06, vol);
    float envelope = smoothstep(0.0, 0.035, t) * (1.0 - smoothstep(0.68, 1.0, t));
    float initial = smoothstep(0.0, 0.028, t) * (1.0 - smoothstep(0.085, 0.30, t));
    float reveal = smoothstep(0.035, 0.19, t) * (1.0 - smoothstep(0.53, 0.89, t));
    float ease = 1.0 - pow(1.0 - t, 2.4);
    vec3 violet = clamp(u_color.rgb, vec3(0.0), vec3(1.0));
    vec3 deep = violet * vec3(0.33, 0.42, 1.0);
    vec3 pink = mix(violet, vec3(0.81, 0.88, 1.0), 0.30);
    vec3 white = mix(violet, vec3(1.0), 0.87);
    vec3 azure = mix(violet, vec3(0.25, 0.85, 1.0), 0.68);
    vec3 ice = mix(azure, vec3(0.93, 0.99, 1.0), 0.68);
    vec3 energy = vec3(0.0);

    // 01 / A short white-hot ignition, hugging the ground.
    float core = exp(-dot(g, g) / (0.015 + 0.025 * vol));
    float bloom = exp(-r * r / 0.105);
    float needle = kr_band(g.y, 0.025) * exp(-abs(g.x) * 5.5);
    energy += initial * (core * white * 2.8 + bloom * deep * 0.70 + needle * pink * 0.95);

    // 02 / Uneven, rapidly expanding pressure front.
    float waveR = (0.11 + 0.81 * ease) * size;
    float rough = (kr_fbm(dir * 6.5 + vec2(time * 2.4, -time * 1.7)) - 0.43) * 0.049;
    float d = r - waveR - rough;
    float waveLife = (1.0 - smoothstep(0.48, 0.98, t)) * envelope;
    float breakup = mix(0.50, 1.0, smoothstep(0.22, 0.69, kr_noise(dir * 11.0 + time * 1.7)));
    float rim = kr_band(d, 0.010) * breakup;
    float rimGlow = kr_band(d, 0.048) * 0.43;
    float after = kr_band(d + 0.067, 0.019) * (0.55 + 0.45 * sin(a * 11.0 + t * 7.0));
    energy += waveLife * (rim * white * 1.45 + rimGlow * deep + after * azure * 0.46);
    energy += waveLife * kr_band(d - 0.017, 0.009) * deep * 0.65;

    // 03 / Two inscribed ritual circles. The markings are geometric,
    // computed analytically; no font or texture is sampled.
    float sealR = (0.39 + 0.15 * smoothstep(0.03, 0.32, t)) * size;
    float outer = kr_stroke(r - sealR, 0.004);
    float inner = kr_stroke(r - sealR * 0.81, 0.003);
    float hair = kr_stroke(r - sealR * 1.065, 0.002);
    float ringGlow = kr_band(r - sealR, 0.026) + 0.5 * kr_band(r - sealR * 0.81, 0.018);
    float phi = a + 0.07 * t;
    float sector = KR_TAU / 12.0;
    float localA = mod(phi + 0.5 * sector, sector) - 0.5 * sector;
    float arc = 1.0 - smoothstep(0.14, 0.17, abs(localA));
    float cuts = 1.0 - smoothstep(0.012, 0.022, abs(sin(phi * 12.0)));
    float ticks = cuts * smoothstep(sealR * 1.075, sealR * 1.09, r) *
                  (1.0 - smoothstep(sealR * 1.16, sealR * 1.175, r));
    vec2 rune = vec2(localA * sealR, r - sealR * 0.90);
    float glyph = min(kr_segment(rune, vec2(-0.027, -0.018), vec2(0.0, 0.020)),
                      kr_segment(rune, vec2(0.0, 0.020), vec2(0.027, -0.018)));
    glyph = min(glyph, kr_segment(rune, vec2(-0.027, -0.018), vec2(0.027, -0.018)));
    glyph = min(glyph, kr_segment(rune, vec2(0.0, -0.025), vec2(0.0, 0.005)));
    float symbols = kr_stroke(glyph, 0.0022);
    float glint = 0.78 + 0.22 * sin(phi * 6.0 - time * 8.0);
    energy += reveal * (ringGlow * deep * 0.40 +
                        (outer * 0.94 + inner * 0.47 + hair * arc * 0.65 + ticks * 0.72 + symbols * 0.76)
                        * pink * glint);
    // Four diamond-shaped anchors on the outer engraving.
    float qa = mod(phi + KR_PI * 0.25, KR_PI * 0.5) - KR_PI * 0.25;
    vec2 mark = vec2(qa * sealR, r - sealR * 1.08);
    float diamond = abs(mark.x) * 0.9 + abs(mark.y);
    energy += reveal * kr_stroke(diamond - 0.019, 0.0028) * ice * 0.95;

    // 03b / Six-point astral seal: two interlocked triangles.
    // The projected lines lie on the same flattened ground plane.
    float sigilR = sealR * 0.69;
    float spin = -0.14 + t * 0.23;
    float sealLine = 0.0;
    float vertexSpark = 0.0;
    for (int i = 0; i < 6; i++) {
        float j = float(i);
        float ang = KR_PI / 6.0 + j * KR_TAU / 6.0 + spin;
        vec2 v0 = sigilR * vec2(cos(ang), sin(ang));
        vec2 v1 = sigilR * vec2(cos(ang + KR_TAU / 3.0), sin(ang + KR_TAU / 3.0));
        float lineD = kr_segment(g, v0, v1);
        sealLine += kr_stroke(lineD, 0.0018) * 0.53 + kr_band(lineD, 0.012) * 0.20;
        vec2 delta = g - v0;
        float star = kr_band(delta.x, 0.0028) * exp(-abs(delta.y) * 63.0)
                   + kr_band(delta.y, 0.0028) * exp(-abs(delta.x) * 63.0);
        float pulse = 0.55 + 0.45 * sin(j * 2.1 - t * 13.0);
        vertexSpark += (star * 0.7 + kr_band(length(delta), 0.010) * 0.5) * pulse;
    }
    float sealLife = smoothstep(0.09, 0.24, t) * (1.0 - smoothstep(0.48, 0.85, t));
    energy += sealLife * (sealLine * azure * 0.68 + vertexSpark * ice * 0.92);

    // Short segmented orbital trails, moving in opposite directions.
    float orbitLife = smoothstep(0.04, 0.17, t) * (1.0 - smoothstep(0.43, 0.82, t));
    for (int i = 0; i < 4; i++) {
        float j = float(i);
        float turn = j * KR_PI * 0.5 + t * 2.3;
        float arcPos = mod(a - turn + KR_TAU, KR_TAU);
        float tailMask = (1.0 - smoothstep(0.04, 0.79, arcPos)) * smoothstep(0.0, 0.025, arcPos);
        float orbitR = sealR * 1.26 + 0.035 * sin(j * 2.0 + t * 4.0);
        float trail = kr_band(r - orbitR, 0.0045 + 0.007 * tailMask) * tailMask;
        float tip = kr_band(length(g - orbitR * vec2(cos(turn + 0.05), sin(turn + 0.05))), 0.011);
        energy += orbitLife * (trail * azure * 0.63 + tip * ice * 0.96);
    }

    // 04 / Purple flame tongues pulled outward by the shock wave.
    // Angular noise is evaluated on a unit circle to avoid a seam.
    float n = kr_fbm(dir * 7.0 + vec2(-time * 3.6, r * 7.0 - time * 4.8));
    float tongues = pow(0.5 + 0.5 * sin(a * 17.0 + 2.8 * n - time * 3.0), 2.4);
    float reach = (0.085 + 0.12 * vol) * (0.30 + 0.70 * tongues) * (0.65 + 0.65 * n);
    float flameBase = waveR - 0.05;
    float fpos = (r - flameBase) / max(reach, 0.001);
    float flame = smoothstep(-0.40, 0.12, fpos) * (1.0 - smoothstep(0.30, 1.0, fpos));
    float torn = smoothstep(0.20, 0.72, n + 0.20 * tongues);
    float hot = kr_band(r - flameBase - 0.010, 0.021) * torn;
    float flameLife = smoothstep(0.035, 0.13, t) * (1.0 - smoothstep(0.38, 0.82, t));
    energy += flameLife * (flame * torn * deep * 1.35 + flame * torn * violet * 0.52 +
                           hot * mix(pink, azure, 0.38) * 0.82);
    // Wispy inner traces, drawn only close to the moving front.
    float filaments = kr_band(d + 0.09 + 0.035 * sin(a * 23.0 + n * 8.0), 0.008);
    energy += flameLife * filaments * deep * 0.51 * smoothstep(0.38, 0.62, n);

    // 05 / Airborne embers. Fixed-count analytic particles and short
    // trajectory-aligned tails. Volume changes reach and brilliance.
    for (int i = 0; i < 28; i++) {
        float k = float(i);
        float h1 = kr_hash(vec2(k, 7.13));
        float h2 = kr_hash(vec2(k, 19.71));
        float h3 = kr_hash(vec2(k, 51.26));
        float angle = KR_TAU * (k / 28.0 + 0.023 * (h1 - 0.5));
        float birth = 0.035 + 0.17 * h2;
        float age = max(t - birth, 0.0);
        float travel = 0.19 + age * (0.68 + 0.49 * h1) * size;
        float lift = (0.12 + 0.28 * h3) * sin(min(age * 2.9, KR_PI));
        vec2 velocity = vec2(cos(angle), 0.55 * sin(angle));
        vec2 pos = velocity * travel + vec2(0.0, lift);
        vec2 tangent = normalize(velocity * (0.68 + 0.49 * h1) +
                        vec2(0.0, (0.12 + 0.28 * h3) * 2.9 * cos(age * 2.9)));
        float life = smoothstep(0.0, 0.045, age) *
                     (1.0 - smoothstep(0.29 + 0.15 * h3, 0.61 + 0.15 * h3, age));
        float radius = (0.004 + 0.004 * h2) * (1.0 - 0.42 * clamp(age, 0.0, 1.0));
        float point = kr_band(length(p - pos), radius);
        float halo = kr_band(length(p - pos), radius * 3.5);
        float tail = kr_band(kr_segment(p, pos, pos - tangent * (0.025 + 0.067 * h1)), radius * 0.55);
        float twinkle = 0.65 + 0.35 * sin(k * 4.1 + time * 19.0);
        energy += life * twinkle * (point * white * 1.45 + halo * violet * 0.27 + tail * pink * 0.54);
    }

    // 05b / Faceted ascending mana shards, not textured particles.
    // Each shard has a luminous facet and an asymmetric blue edge.
    for (int i = 0; i < 9; i++) {
        float j = float(i);
        float h = kr_hash(vec2(j, 81.7));
        float h2 = kr_hash(vec2(j, 33.4));
        float angle = j * KR_TAU / 9.0 + 0.28 * h;
        float birth = 0.10 + 0.10 * h;
        float age = max(t - birth, 0.0);
        float spread = (0.23 + 0.18 * h + 0.26 * age) * size;
        vec2 pos = vec2(cos(angle), 0.55 * sin(angle)) * spread;
        pos.y += age * (0.62 + 0.45 * h2) - 0.24 * age * age;
        vec2 q = p - pos;
        float tilt = 0.40 * sin(j * 3.7 + age * 5.0);
        q = vec2(q.x * cos(tilt) - q.y * sin(tilt), q.x * sin(tilt) + q.y * cos(tilt));
        float w = 0.007 + 0.005 * h;
        float l = 0.021 + 0.012 * h2;
        float shape = abs(q.x) / w + abs(q.y) / l;
        float fill = 1.0 - smoothstep(0.75, 1.0, shape);
        float facet = fill * smoothstep(-0.002, 0.002, q.x);
        float outline = kr_band(shape - 0.83, 0.16);
        float glow = exp(-dot(q, q) / (0.0014 + 0.0005 * h));
        float life = smoothstep(0.0, 0.07, age) * (1.0 - smoothstep(0.30, 0.60, age));
        energy += life * (glow * azure * 0.17 + fill * violet * 0.55 +
                          facet * azure * 0.90 + outline * ice * 0.85);
    }

    // 06 / A subtle lingering pool of ground light. No solid background.
    float pool = exp(-r * r / 0.25) * (0.50 + 0.50 * kr_noise(g * 12.0 + time));
    energy += reveal * pool * deep * 0.19;

    // Additive output: COLOR.rgb is the light already, alpha fixed to 1 so
    // Godot's blend_add reproduces the same "src + dst" result as the WebGL page.
    energy *= envelope * power * mix(0.76, 1.22, vol) * clamp(u_color.a, 0.0, 1.0);
    float edge = 1.0 - smoothstep(0.90, 1.0, max(abs(p.x), abs(p.y)));
    energy *= edge;
    vec3 light = 1.0 - exp(-max(energy, vec3(0.0)));
    COLOR = vec4(light, 1.0);
}
