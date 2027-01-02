#version 300 es
precision highp float;
precision highp int;

uniform highp vec4 type_Uniforms[11];
uniform highp sampler2D Lights;
uniform highp sampler2D Hues;
uniform highp sampler2D Art;

in highp vec3 v0;
in highp vec3 v1;
in highp vec3 v2;
in highp vec3 v3;
layout(location = 0) out highp vec4 out_var_SV_Target0;

void main()
{
    highp vec4 _91 = texture(Art, v0.xy);
    if (_91.w == 0.0)
    {
        discard;
    }
    int _98 = int(v2.y);
    bool _101 = v2.z > 1.0;
    highp float _105;
    if (_101)
    {
        _105 = v2.z - 1.0;
    }
    else
    {
        _105 = v2.z;
    }
    if (_105 == 0.0)
    {
        discard;
    }
    highp float _118;
    int _119;
    if (_98 >= 20)
    {
        _118 = (_91.x < 0.0199999995529651641845703125) ? 0.0 : v2.x;
        _119 = _98 - 20;
    }
    else
    {
        _118 = v2.x;
        _119 = _98;
    }
    bool _136;
    if (_119 != 1)
    {
        bool _129;
        if (_119 == 2)
        {
            _129 = _91.x == _91.y;
        }
        else
        {
            _129 = false;
        }
        bool _135;
        if (_129)
        {
            _135 = _91.x == _91.z;
        }
        else
        {
            _135 = false;
        }
        _136 = _135;
    }
    else
    {
        _136 = true;
    }
    highp vec4 _313;
    highp float _314;
    if (_136)
    {
        highp float _142 = fract(_118 * 0.0625);
        highp vec4 _153 = texture(Hues, vec2(clamp((_91.x * 0.0625) + _142, _142 + 0.0009765619761310517787933349609375, _142 + 0.0615234375), fract(_118 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
        _313 = vec4(_153.x, _153.y, _153.z, _91.w);
        _314 = _105;
    }
    else
    {
        highp vec4 _311;
        highp float _312;
        if (_119 == 3)
        {
            bool _165;
            if (_91.x <= 0.039999999105930328369140625)
            {
                _165 = _91.y > 0.039999999105930328369140625;
            }
            else
            {
                _165 = true;
            }
            bool _171;
            if (!_165)
            {
                _171 = _91.z > 0.039999999105930328369140625;
            }
            else
            {
                _171 = true;
            }
            highp vec4 _187;
            if (_171)
            {
                highp float _175 = fract(_118 * 0.0625);
                highp vec4 _185 = texture(Hues, vec2(clamp(0.0625 + _175, _175 + 0.0009765619761310517787933349609375, _175 + 0.0615234375), fract(_118 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
                _187 = vec4(_185.x, _185.y, _185.z, _91.w);
            }
            else
            {
                _187 = _91;
            }
            _311 = _187;
            _312 = _105;
        }
        else
        {
            highp vec4 _309;
            highp float _310;
            if (_119 == 4)
            {
                highp float _193 = fract(_118 * 0.0625);
                highp vec4 _203 = texture(Hues, vec2(clamp(0.0625 + _193, _193 + 0.0009765619761310517787933349609375, _193 + 0.0615234375), fract(_118 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
                _309 = vec4(_203.x, _203.y, _203.z, _91.w);
                _310 = _105;
            }
            else
            {
                highp vec4 _307;
                highp float _308;
                if (_119 == 5)
                {
                    highp vec3 _209 = normalize(vec3(0.0, 1.0, 1.0));
                    highp float _213 = max(dot(normalize(v1), _209), 0.0) * 0.5;
                    highp float _217 = _213 + (-0.35355341434478759765625);
                    highp vec3 _222 = _91.xyz * ((_213 + 0.5) + ((type_Uniforms[8].z * _217) - _217));
                    _307 = vec4(_222.x, _222.y, _222.z, _91.w);
                    _308 = _105;
                }
                else
                {
                    highp vec4 _305;
                    highp float _306;
                    if (_119 == 6)
                    {
                        highp float _230 = fract(_118 * 0.0625);
                        highp vec3 _243 = normalize(vec3(0.0, 1.0, 1.0));
                        highp float _247 = max(dot(normalize(v1), _243), 0.0) * 0.5;
                        highp float _251 = _247 + (-0.35355341434478759765625);
                        highp vec3 _255 = texture(Hues, vec2(clamp((_91.x * 0.0625) + _230, _230 + 0.0009765619761310517787933349609375, _230 + 0.0615234375), fract(_118 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875)).xyz * ((_247 + 0.5) + ((type_Uniforms[8].z * _251) - _251));
                        _305 = vec4(_255.x, _255.y, _255.z, _91.w);
                        _306 = _105;
                    }
                    else
                    {
                        highp vec4 _303;
                        highp float _304;
                        if (_119 == 7)
                        {
                            _303 = vec4(vec3(0.0).x, vec3(0.0).y, vec3(0.0).z, _91.w);
                            _304 = 1.0 - (_91.x * 1.5);
                        }
                        else
                        {
                            bool _265 = _119 == 8;
                            highp vec4 _301;
                            if (_265)
                            {
                                _301 = vec4(vec3(0.0).x, vec3(0.0).y, vec3(0.0).z, _91.w);
                            }
                            else
                            {
                                highp vec4 _300;
                                if (_119 == 9)
                                {
                                    highp vec4 _279 = texture(Lights, vec2(_91.x, (v2.x - 1.5) * 0.01587301678955554962158203125));
                                    _300 = vec4(_279.x, _279.y, _279.z, _91.w);
                                }
                                else
                                {
                                    highp vec4 _299;
                                    if (_119 == 10)
                                    {
                                        highp float _286 = fract(_118 * 0.0625);
                                        highp vec4 _297 = texture(Hues, vec2(clamp((_91.y * 0.0625) + _286, _286 + 0.0009765619761310517787933349609375, _286 + 0.0615234375), fract(_118 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
                                        _299 = vec4(_297.x, _297.y, _297.z, _91.w);
                                    }
                                    else
                                    {
                                        _299 = _91;
                                    }
                                    _300 = _299;
                                }
                                _301 = _300;
                            }
                            _303 = _301;
                            _304 = _265 ? 0.4000000059604644775390625 : _105;
                        }
                        _305 = _303;
                        _306 = _304;
                    }
                    _307 = _305;
                    _308 = _306;
                }
                _309 = _307;
                _310 = _308;
            }
            _311 = _309;
            _312 = _310;
        }
        _313 = _311;
        _314 = _312;
    }
    bool _320;
    if (_101)
    {
        _320 = type_Uniforms[8].w > 0.0;
    }
    else
    {
        _320 = false;
    }
    highp float _382;
    if (_320)
    {
        highp vec2 _16 = (v3.xy * type_Uniforms[8].xy) * 0.5;
        highp float _17 = dot(_16, _16);
        highp float _332;
        if (_17 == 0.0)
        {
            _332 = 9.9999996802856924650656260769173e+37;
        }
        else
        {
            _332 = inversesqrt(_17);
        }
        highp float _337;
        if (_332 == 0.0)
        {
            _337 = 9.9999996802856924650656260769173e+37;
        }
        else
        {
            _337 = 1.0 / _332;
        }
        highp float _19 = -0.85000002384185791015625;
        highp float _20 = _337 * type_Uniforms[10].z + _19;
        if (_20 < 0.0)
        {
            discard;
        }
        highp float _350;
        if ((_337 * type_Uniforms[10].z + (-1.0)) < 0.0)
        {
            highp float _22 = _20 * 6.666666507720947265625;
            highp float _24 = _22 * (_22 * _22);
            if ((_314 * _24 + (-0.0199999995529651641845703125)) < 0.0)
            {
                discard;
            }
            _350 = _314 * _24;
        }
        else
        {
            _350 = _314;
        }
        _382 = _350;
    }
    else
    {
        bool _356;
        if (_101)
        {
            _356 = type_Uniforms[8].w < 0.0;
        }
        else
        {
            _356 = false;
        }
        highp float _381;
        if (_356)
        {
            highp float _371 = min(length(((v3.xy * type_Uniforms[8].xy) * 0.5) - type_Uniforms[9].xy) * type_Uniforms[10].z, 1.0);
            highp float _376 = floor(((_371 * _371) * _371) * 255.0) * 0.0039215688593685626983642578125;
            if (_376 == 0.0)
            {
                discard;
            }
            _381 = _314 * _376;
        }
        else
        {
            _381 = _314;
        }
        _382 = _381;
    }
    if (_119 == 11)
    {
        highp vec2 _396 = (fract(floor(((v3.xy * 0.5) + vec2(0.5)) * type_Uniforms[8].xy) * 0.25) * 4.0) * 0.5;
        highp vec2 _398 = fract(_396) * 2.0;
        highp vec2 _399 = floor(_396);
        highp float _401 = _398.y;
        highp float _408 = _399.y;
        if ((_382 * 16.0) <= ((((4.0 * ((2.0 * abs(_398.x - _401)) + _401)) + (2.0 * abs(_399.x - _408))) + _408) + 0.5))
        {
            discard;
        }
    }
    out_var_SV_Target0 = _313 * _382;
}
