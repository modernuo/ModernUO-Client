#version 300 es

invariant gl_Position;

uniform vec4 type_Uniforms[11];
layout(location = 0) in vec2 in_var_POSITION0;
layout(location = 1) in vec4 in_var_TEXCOORD2;
layout(location = 2) in vec4 in_var_TEXCOORD3;
layout(location = 3) in vec2 in_var_TEXCOORD4;
layout(location = 4) in vec4 in_var_TEXCOORD5;
out vec3 v0;
out vec3 v1;
out vec3 v2;
out vec3 v3;

void main()
{
    float _16 = in_var_TEXCOORD5.x + (in_var_TEXCOORD5.y * 256.0);
    float _75 = floor(in_var_TEXCOORD5.w * 0.25);
    float _77 = in_var_TEXCOORD5.w - (_75 * 4.0);
    float _79 = floor(_77 * 0.5);
    vec3 _139;
    float _140;
    float _141;
    if (_75 != 0.0)
    {
        float _120;
        float _121;
        if (in_var_POSITION0.y != 0.0)
        {
            float _106;
            if (in_var_POSITION0.x != 0.0)
            {
                _106 = in_var_TEXCOORD3.x + in_var_TEXCOORD3.z;
            }
            else
            {
                _106 = in_var_TEXCOORD3.x;
            }
            _120 = in_var_TEXCOORD3.y + (_16 * 0.5);
            _121 = _106;
        }
        else
        {
            float _119;
            if (in_var_POSITION0.x != 0.0)
            {
                _119 = in_var_TEXCOORD4.y;
            }
            else
            {
                _119 = in_var_TEXCOORD3.w;
            }
            _120 = in_var_TEXCOORD3.y;
            _121 = _119;
        }
        _139 = vec3(0.0, 8.0, 1.0);
        _140 = _120;
        _141 = _121;
    }
    else
    {
        _139 = vec3(_16, in_var_TEXCOORD5.z, in_var_TEXCOORD4.y);
        _140 = (in_var_POSITION0.y * in_var_TEXCOORD3.w) + in_var_TEXCOORD3.y;
        _141 = (in_var_POSITION0.x * in_var_TEXCOORD3.z) + in_var_TEXCOORD3.x;
    }
    vec4 _144 = vec4(_141, _140, in_var_TEXCOORD4.x, 1.0);
    mat4 _167 = mat4(type_Uniforms[4], type_Uniforms[5], type_Uniforms[6], type_Uniforms[7]);
    float _168 = _167[0].x;
    float _169 = _167[1].x;
    float _170 = _167[2].x;
    float _171 = _167[3].x;
    vec4 _172 = vec4(_168, _169, _170, _171);
    float _26 = dot(_144, _172);
    float _173 = _167[0].y;
    float _174 = _167[1].y;
    float _175 = _167[2].y;
    float _176 = _167[3].y;
    vec4 _177 = vec4(_173, _174, _175, _176);
    float _27 = dot(_144, _177);
    float _178 = _167[0].z;
    float _179 = _167[1].z;
    float _180 = _167[2].z;
    float _181 = _167[3].z;
    vec4 _182 = vec4(_178, _179, _180, _181);
    float _28 = dot(_144, _182);
    float _183 = _167[0].w;
    float _184 = _167[1].w;
    float _185 = _167[2].w;
    float _186 = _167[3].w;
    vec4 _187 = vec4(_183, _184, _185, _186);
    float _29 = dot(_144, _187);
    vec4 _188 = vec4(_26, _27, _28, _29);
    mat4 _190 = mat4(type_Uniforms[0], type_Uniforms[1], type_Uniforms[2], type_Uniforms[3]);
    float _191 = _190[0].x;
    float _192 = _190[1].x;
    float _193 = _190[2].x;
    float _194 = _190[3].x;
    vec4 _195 = vec4(_191, _192, _193, _194);
    float _30 = dot(_188, _195);
    float _196 = _190[0].y;
    float _197 = _190[1].y;
    float _198 = _190[2].y;
    float _199 = _190[3].y;
    vec4 _200 = vec4(_196, _197, _198, _199);
    float _31 = dot(_188, _200);
    float _201 = _190[0].z;
    float _202 = _190[1].z;
    float _203 = _190[2].z;
    float _204 = _190[3].z;
    vec4 _205 = vec4(_201, _202, _203, _204);
    float _32 = dot(_188, _205);
    float _206 = _190[0].w;
    float _207 = _190[1].w;
    float _208 = _190[2].w;
    float _209 = _190[3].w;
    vec4 _210 = vec4(_206, _207, _208, _209);
    float _33 = dot(_188, _210);
    vec4 _211 = vec4(_30, _31, _32, _33);
    float _24 = _30 - type_Uniforms[10].x;
    _211.x = _24;
    float _25 = _31 + type_Uniforms[10].y;
    _211.y = _25;
    float _221 = _25 * type_Uniforms[9].z;
    float _222 = _32 * 2.0;
    float _223 = _222 - _33;
    vec4 _224 = vec4(_24, _221, _223, _33);
    gl_Position = _224;
    v0 = vec3((abs(in_var_POSITION0.x - (_77 - (_79 * 2.0))) * in_var_TEXCOORD2.z) + in_var_TEXCOORD2.x, (abs(in_var_POSITION0.y - _79) * in_var_TEXCOORD2.w) + in_var_TEXCOORD2.y, 0.0);
    v1 = vec3(0.0, 0.0, 1.0);
    v2 = _139;
    v3 = _211.xyz;
}
