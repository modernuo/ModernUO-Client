#version 300 es

invariant gl_Position;

uniform vec4 type_Uniforms[10];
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
    float _78 = floor(in_var_TEXCOORD5.w * 0.25);
    float _80 = in_var_TEXCOORD5.w - (_78 * 4.0);
    float _82 = floor(_80 * 0.5);
    vec3 _142;
    float _143;
    float _144;
    if (_78 != 0.0)
    {
        float _123;
        float _124;
        if (in_var_POSITION0.y != 0.0)
        {
            float _109;
            if (in_var_POSITION0.x != 0.0)
            {
                _109 = in_var_TEXCOORD3.x + in_var_TEXCOORD3.z;
            }
            else
            {
                _109 = in_var_TEXCOORD3.x;
            }
            _123 = in_var_TEXCOORD3.y + (_16 * 0.5);
            _124 = _109;
        }
        else
        {
            float _122;
            if (in_var_POSITION0.x != 0.0)
            {
                _122 = in_var_TEXCOORD4.y;
            }
            else
            {
                _122 = in_var_TEXCOORD3.w;
            }
            _123 = in_var_TEXCOORD3.y;
            _124 = _122;
        }
        _142 = vec3(0.0, 8.0, 1.0);
        _143 = _123;
        _144 = _124;
    }
    else
    {
        _142 = vec3(_16, in_var_TEXCOORD5.z, in_var_TEXCOORD4.y);
        _143 = (in_var_POSITION0.y * in_var_TEXCOORD3.w) + in_var_TEXCOORD3.y;
        _144 = (in_var_POSITION0.x * in_var_TEXCOORD3.z) + in_var_TEXCOORD3.x;
    }
    vec4 _147 = vec4(_144, _143, in_var_TEXCOORD4.x, 1.0);
    mat4 _170 = mat4(type_Uniforms[4], type_Uniforms[5], type_Uniforms[6], type_Uniforms[7]);
    float _171 = _170[0].x;
    float _172 = _170[1].x;
    float _173 = _170[2].x;
    float _174 = _170[3].x;
    vec4 _175 = vec4(_171, _172, _173, _174);
    float _30 = dot(_147, _175);
    float _176 = _170[0].y;
    float _177 = _170[1].y;
    float _178 = _170[2].y;
    float _179 = _170[3].y;
    vec4 _180 = vec4(_176, _177, _178, _179);
    float _31 = dot(_147, _180);
    float _181 = _170[0].z;
    float _182 = _170[1].z;
    float _183 = _170[2].z;
    float _184 = _170[3].z;
    vec4 _185 = vec4(_181, _182, _183, _184);
    float _32 = dot(_147, _185);
    float _186 = _170[0].w;
    float _187 = _170[1].w;
    float _188 = _170[2].w;
    float _189 = _170[3].w;
    vec4 _190 = vec4(_186, _187, _188, _189);
    float _33 = dot(_147, _190);
    vec4 _191 = vec4(_30, _31, _32, _33);
    mat4 _193 = mat4(type_Uniforms[0], type_Uniforms[1], type_Uniforms[2], type_Uniforms[3]);
    float _194 = _193[0].x;
    float _195 = _193[1].x;
    float _196 = _193[2].x;
    float _197 = _193[3].x;
    vec4 _198 = vec4(_194, _195, _196, _197);
    float _34 = dot(_191, _198);
    float _199 = _193[0].y;
    float _200 = _193[1].y;
    float _201 = _193[2].y;
    float _202 = _193[3].y;
    vec4 _203 = vec4(_199, _200, _201, _202);
    float _35 = dot(_191, _203);
    float _204 = _193[0].z;
    float _205 = _193[1].z;
    float _206 = _193[2].z;
    float _207 = _193[3].z;
    vec4 _208 = vec4(_204, _205, _206, _207);
    float _36 = dot(_191, _208);
    float _209 = _193[0].w;
    float _210 = _193[1].w;
    float _211 = _193[2].w;
    float _212 = _193[3].w;
    vec4 _213 = vec4(_209, _210, _211, _212);
    float _37 = dot(_191, _213);
    vec4 _214 = vec4(_34, _35, _36, _37);
    float _24 = 1.0 / type_Uniforms[8].x;
    float _25 = 0.5 * _24;
    float _26 = _34 - _25;
    _214.x = _26;
    float _27 = 1.0 / type_Uniforms[8].y;
    float _28 = 0.5 * _27;
    float _29 = _35 + _28;
    _214.y = _29;
    float _224 = _29 * type_Uniforms[9].x;
    float _225 = _36 * 2.0;
    float _226 = _225 - _37;
    vec4 _227 = vec4(_26, _224, _226, _37);
    gl_Position = _227;
    v0 = vec3((abs(in_var_POSITION0.x - (_80 - (_82 * 2.0))) * in_var_TEXCOORD2.z) + in_var_TEXCOORD2.x, (abs(in_var_POSITION0.y - _82) * in_var_TEXCOORD2.w) + in_var_TEXCOORD2.y, 0.0);
    v1 = vec3(0.0, 0.0, 1.0);
    v2 = _142;
    v3 = _214.xyz;
}
