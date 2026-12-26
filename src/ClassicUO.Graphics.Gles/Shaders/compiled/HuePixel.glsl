#version 300 es
precision highp float;
precision highp int;

uniform highp vec4 type_Uniforms[10];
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
    highp vec4 _119 = texture(Art, v0.xy);
    if (_119.w == 0.0)
    {
        discard;
    }
    int _126 = int(v2.y);
    bool _129 = v2.z > 1.0;
    highp float _132;
    if (_129)
    {
        _132 = v2.z - 1.0;
    }
    else
    {
        _132 = v2.z;
    }
    if (_132 == 0.0)
    {
        discard;
    }
    highp float _145;
    int _146;
    if (_126 >= 20)
    {
        _145 = (_119.x < 0.0199999995529651641845703125) ? 0.0 : v2.x;
        _146 = _126 - 20;
    }
    else
    {
        _145 = v2.x;
        _146 = _126;
    }
    bool _163;
    if (_146 != 1)
    {
        bool _156;
        if (_146 == 2)
        {
            _156 = _119.x == _119.y;
        }
        else
        {
            _156 = false;
        }
        bool _162;
        if (_156)
        {
            _162 = _119.x == _119.z;
        }
        else
        {
            _162 = false;
        }
        _163 = _162;
    }
    else
    {
        _163 = true;
    }
    highp vec4 _328;
    highp float _329;
    if (_163)
    {
        highp float _169 = fract(_145 * 0.0625);
        highp float _30 = 1.0 / 16384.0;
        highp float _33 = 16384.0 - 1.0;
        highp vec4 _178 = texture(Hues, vec2(clamp(_169 + (_119.x * 0.0625), _169 + 0.0009765625, _169 + 0.0615234375), (fract(_145 * _30) * 16384.0) * (1.0 / _33)));
        _328 = vec4(_178.x, _178.y, _178.z, _119.w);
        _329 = _132;
    }
    else
    {
        highp vec4 _326;
        highp float _327;
        if (_146 == 3)
        {
            bool _190;
            if (_119.x <= 0.039999999105930328369140625)
            {
                _190 = _119.y > 0.039999999105930328369140625;
            }
            else
            {
                _190 = true;
            }
            bool _196;
            if (!_190)
            {
                _196 = _119.z > 0.039999999105930328369140625;
            }
            else
            {
                _196 = true;
            }
            highp vec4 _210;
            if (_196)
            {
                highp float _200 = fract(_145 * 0.0625);
                highp float _36 = 1.0 / 16384.0;
                highp float _39 = 16384.0 - 1.0;
                highp vec4 _208 = texture(Hues, vec2(clamp(_200 + 0.0625, _200 + 0.0009765625, _200 + 0.0615234375), (fract(_145 * _36) * 16384.0) * (1.0 / _39)));
                _210 = vec4(_208.x, _208.y, _208.z, _119.w);
            }
            else
            {
                _210 = _119;
            }
            _326 = _210;
            _327 = _132;
        }
        else
        {
            highp vec4 _324;
            highp float _325;
            if (_146 == 4)
            {
                highp float _216 = fract(_145 * 0.0625);
                highp float _42 = 1.0 / 16384.0;
                highp float _45 = 16384.0 - 1.0;
                highp vec4 _224 = texture(Hues, vec2(clamp(_216 + 0.0625, _216 + 0.0009765625, _216 + 0.0615234375), (fract(_145 * _42) * 16384.0) * (1.0 / _45)));
                _324 = vec4(_224.x, _224.y, _224.z, _119.w);
                _325 = _132;
            }
            else
            {
                highp vec4 _322;
                highp float _323;
                if (_146 == 5)
                {
                    highp vec3 _230 = normalize(vec3(0.0, 1.0, 1.0));
                    highp float _234 = max(dot(normalize(v1), _230), 0.0) * 0.5;
                    highp float _238 = _234 + (-0.35355341434478759765625);
                    highp vec3 _243 = _119.xyz * ((_234 + 0.5) + ((type_Uniforms[8].z * _238) - _238));
                    _322 = vec4(_243.x, _243.y, _243.z, _119.w);
                    _323 = _132;
                }
                else
                {
                    highp vec4 _320;
                    highp float _321;
                    if (_146 == 6)
                    {
                        highp float _251 = fract(_145 * 0.0625);
                        highp float _48 = 1.0 / 16384.0;
                        highp float _51 = 16384.0 - 1.0;
                        highp vec3 _262 = normalize(vec3(0.0, 1.0, 1.0));
                        highp float _266 = max(dot(normalize(v1), _262), 0.0) * 0.5;
                        highp float _270 = _266 + (-0.35355341434478759765625);
                        highp vec3 _274 = texture(Hues, vec2(clamp(_251 + (_119.x * 0.0625), _251 + 0.0009765625, _251 + 0.0615234375), (fract(_145 * _48) * 16384.0) * (1.0 / _51))).xyz * ((_266 + 0.5) + ((type_Uniforms[8].z * _270) - _270));
                        _320 = vec4(_274.x, _274.y, _274.z, _119.w);
                        _321 = _132;
                    }
                    else
                    {
                        highp vec4 _318;
                        highp float _319;
                        if (_146 == 7)
                        {
                            _318 = vec4(vec3(0.0).x, vec3(0.0).y, vec3(0.0).z, _119.w);
                            _319 = 1.0 - (_119.x * 1.5);
                        }
                        else
                        {
                            bool _282 = _146 == 8;
                            highp vec4 _316;
                            if (_282)
                            {
                                _316 = vec4(vec3(0.0).x, vec3(0.0).y, vec3(0.0).z, _119.w);
                            }
                            else
                            {
                                highp vec4 _315;
                                if (_146 == 9)
                                {
                                    highp vec4 _296 = texture(Lights, vec2(_119.x, (v2.x - 1.5) * 0.01587301678955554962158203125));
                                    _315 = vec4(_296.x, _296.y, _296.z, _119.w);
                                }
                                else
                                {
                                    highp vec4 _314;
                                    if (_146 == 10)
                                    {
                                        highp float _303 = fract(_145 * 0.0625);
                                        highp float _54 = 1.0 / 16384.0;
                                        highp float _57 = 16384.0 - 1.0;
                                        highp vec4 _312 = texture(Hues, vec2(clamp(_303 + (_119.y * 0.0625), _303 + 0.0009765625, _303 + 0.0615234375), (fract(_145 * _54) * 16384.0) * (1.0 / _57)));
                                        _314 = vec4(_312.x, _312.y, _312.z, _119.w);
                                    }
                                    else
                                    {
                                        _314 = _119;
                                    }
                                    _315 = _314;
                                }
                                _316 = _315;
                            }
                            _318 = _316;
                            _319 = _282 ? 0.4000000059604644775390625 : _132;
                        }
                        _320 = _318;
                        _321 = _319;
                    }
                    _322 = _320;
                    _323 = _321;
                }
                _324 = _322;
                _325 = _323;
            }
            _326 = _324;
            _327 = _325;
        }
        _328 = _326;
        _329 = _327;
    }
    bool _335;
    if (_129)
    {
        _335 = type_Uniforms[8].w > 0.0;
    }
    else
    {
        _335 = false;
    }
    highp float _357;
    if (_335)
    {
        highp vec2 _19 = (v3.xy * type_Uniforms[8].xy) * 0.5;
        highp float _20 = dot(_19, _19);
        if (_20 == 0.0)
        {
            discard;
        }
        highp float _23 = (1.0 / inversesqrt(_20)) * (1.0 / type_Uniforms[8].w);
        if (_23 < 0.85000002384185791015625)
        {
            discard;
        }
        highp float _356;
        if (_23 < 1.0)
        {
            highp float _25 = 1.0 / 0.1500000059604644775390625;
            highp float _26 = (_23 - 0.85000002384185791015625) * _25;
            highp float _29 = (_26 * (_26 * _26)) * _329;
            if (_29 < 0.0199999995529651641845703125)
            {
                discard;
            }
            _356 = _29;
        }
        else
        {
            _356 = _329;
        }
        _357 = _356;
    }
    else
    {
        _357 = _329;
    }
    if (_146 == 11)
    {
        highp vec2 _371 = (fract(floor(((v3.xy * 0.5) + vec2(0.5)) * type_Uniforms[8].xy) * 0.25) * 4.0) * 0.5;
        highp vec2 _373 = fract(_371) * 2.0;
        highp vec2 _374 = floor(_371);
        highp float _376 = _373.y;
        highp float _383 = _374.y;
        if ((_357 * 16.0) <= ((((4.0 * ((2.0 * abs(_373.x - _376)) + _376)) + (2.0 * abs(_374.x - _383))) + _383) + 0.5))
        {
            discard;
        }
    }
    out_var_SV_Target0 = _328 * _357;
}
