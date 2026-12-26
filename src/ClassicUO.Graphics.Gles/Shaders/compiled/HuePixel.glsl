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
    highp vec4 _89 = texture(Art, v0.xy);
    if (_89.w == 0.0)
    {
        discard;
    }
    int _96 = int(v2.y);
    bool _99 = v2.z > 1.0;
    highp float _103;
    if (_99)
    {
        _103 = v2.z - 1.0;
    }
    else
    {
        _103 = v2.z;
    }
    if (_103 == 0.0)
    {
        discard;
    }
    highp float _116;
    int _117;
    if (_96 >= 20)
    {
        _116 = (_89.x < 0.0199999995529651641845703125) ? 0.0 : v2.x;
        _117 = _96 - 20;
    }
    else
    {
        _116 = v2.x;
        _117 = _96;
    }
    bool _134;
    if (_117 != 1)
    {
        bool _127;
        if (_117 == 2)
        {
            _127 = _89.x == _89.y;
        }
        else
        {
            _127 = false;
        }
        bool _133;
        if (_127)
        {
            _133 = _89.x == _89.z;
        }
        else
        {
            _133 = false;
        }
        _134 = _133;
    }
    else
    {
        _134 = true;
    }
    highp vec4 _311;
    highp float _312;
    if (_134)
    {
        highp float _140 = fract(_116 * 0.0625);
        highp vec4 _151 = texture(Hues, vec2(clamp((_89.x * 0.0625) + _140, _140 + 0.0009765619761310517787933349609375, _140 + 0.0615234375), fract(_116 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
        _311 = vec4(_151.x, _151.y, _151.z, _89.w);
        _312 = _103;
    }
    else
    {
        highp vec4 _309;
        highp float _310;
        if (_117 == 3)
        {
            bool _163;
            if (_89.x <= 0.039999999105930328369140625)
            {
                _163 = _89.y > 0.039999999105930328369140625;
            }
            else
            {
                _163 = true;
            }
            bool _169;
            if (!_163)
            {
                _169 = _89.z > 0.039999999105930328369140625;
            }
            else
            {
                _169 = true;
            }
            highp vec4 _185;
            if (_169)
            {
                highp float _173 = fract(_116 * 0.0625);
                highp vec4 _183 = texture(Hues, vec2(clamp(0.0625 + _173, _173 + 0.0009765619761310517787933349609375, _173 + 0.0615234375), fract(_116 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
                _185 = vec4(_183.x, _183.y, _183.z, _89.w);
            }
            else
            {
                _185 = _89;
            }
            _309 = _185;
            _310 = _103;
        }
        else
        {
            highp vec4 _307;
            highp float _308;
            if (_117 == 4)
            {
                highp float _191 = fract(_116 * 0.0625);
                highp vec4 _201 = texture(Hues, vec2(clamp(0.0625 + _191, _191 + 0.0009765619761310517787933349609375, _191 + 0.0615234375), fract(_116 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
                _307 = vec4(_201.x, _201.y, _201.z, _89.w);
                _308 = _103;
            }
            else
            {
                highp vec4 _305;
                highp float _306;
                if (_117 == 5)
                {
                    highp vec3 _207 = normalize(vec3(0.0, 1.0, 1.0));
                    highp float _211 = max(dot(normalize(v1), _207), 0.0) * 0.5;
                    highp float _215 = _211 + (-0.35355341434478759765625);
                    highp vec3 _220 = _89.xyz * ((_211 + 0.5) + ((type_Uniforms[8].z * _215) - _215));
                    _305 = vec4(_220.x, _220.y, _220.z, _89.w);
                    _306 = _103;
                }
                else
                {
                    highp vec4 _303;
                    highp float _304;
                    if (_117 == 6)
                    {
                        highp float _228 = fract(_116 * 0.0625);
                        highp vec3 _241 = normalize(vec3(0.0, 1.0, 1.0));
                        highp float _245 = max(dot(normalize(v1), _241), 0.0) * 0.5;
                        highp float _249 = _245 + (-0.35355341434478759765625);
                        highp vec3 _253 = texture(Hues, vec2(clamp((_89.x * 0.0625) + _228, _228 + 0.0009765619761310517787933349609375, _228 + 0.0615234375), fract(_116 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875)).xyz * ((_245 + 0.5) + ((type_Uniforms[8].z * _249) - _249));
                        _303 = vec4(_253.x, _253.y, _253.z, _89.w);
                        _304 = _103;
                    }
                    else
                    {
                        highp vec4 _301;
                        highp float _302;
                        if (_117 == 7)
                        {
                            _301 = vec4(vec3(0.0).x, vec3(0.0).y, vec3(0.0).z, _89.w);
                            _302 = 1.0 - (_89.x * 1.5);
                        }
                        else
                        {
                            bool _263 = _117 == 8;
                            highp vec4 _299;
                            if (_263)
                            {
                                _299 = vec4(vec3(0.0).x, vec3(0.0).y, vec3(0.0).z, _89.w);
                            }
                            else
                            {
                                highp vec4 _298;
                                if (_117 == 9)
                                {
                                    highp vec4 _277 = texture(Lights, vec2(_89.x, (v2.x - 1.5) * 0.01587301678955554962158203125));
                                    _298 = vec4(_277.x, _277.y, _277.z, _89.w);
                                }
                                else
                                {
                                    highp vec4 _297;
                                    if (_117 == 10)
                                    {
                                        highp float _284 = fract(_116 * 0.0625);
                                        highp vec4 _295 = texture(Hues, vec2(clamp((_89.y * 0.0625) + _284, _284 + 0.0009765619761310517787933349609375, _284 + 0.0615234375), fract(_116 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
                                        _297 = vec4(_295.x, _295.y, _295.z, _89.w);
                                    }
                                    else
                                    {
                                        _297 = _89;
                                    }
                                    _298 = _297;
                                }
                                _299 = _298;
                            }
                            _301 = _299;
                            _302 = _263 ? 0.4000000059604644775390625 : _103;
                        }
                        _303 = _301;
                        _304 = _302;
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
    bool _318;
    if (_99)
    {
        _318 = type_Uniforms[8].w > 0.0;
    }
    else
    {
        _318 = false;
    }
    highp float _348;
    if (_318)
    {
        highp vec2 _16 = (v3.xy * type_Uniforms[8].xy) * 0.5;
        highp float _17 = dot(_16, _16);
        highp float _329;
        if (_17 == 0.0)
        {
            _329 = 9.9999996802856924650656260769173e+37;
        }
        else
        {
            _329 = inversesqrt(_17);
        }
        highp float _334;
        if (_329 == 0.0)
        {
            _334 = 9.9999996802856924650656260769173e+37;
        }
        else
        {
            _334 = 1.0 / _329;
        }
        highp float _19 = -0.85000002384185791015625;
        highp float _20 = _334 * type_Uniforms[9].w + _19;
        if (_20 < 0.0)
        {
            discard;
        }
        highp float _347;
        if ((_334 * type_Uniforms[9].w + (-1.0)) < 0.0)
        {
            highp float _22 = _20 * 6.666666507720947265625;
            highp float _24 = _22 * (_22 * _22);
            if ((_312 * _24 + (-0.0199999995529651641845703125)) < 0.0)
            {
                discard;
            }
            _347 = _312 * _24;
        }
        else
        {
            _347 = _312;
        }
        _348 = _347;
    }
    else
    {
        _348 = _312;
    }
    if (_117 == 11)
    {
        highp vec2 _362 = (fract(floor(((v3.xy * 0.5) + vec2(0.5)) * type_Uniforms[8].xy) * 0.25) * 4.0) * 0.5;
        highp vec2 _364 = fract(_362) * 2.0;
        highp vec2 _365 = floor(_362);
        highp float _367 = _364.y;
        highp float _374 = _365.y;
        if ((_348 * 16.0) <= ((((4.0 * ((2.0 * abs(_364.x - _367)) + _367)) + (2.0 * abs(_365.x - _374))) + _374) + 0.5))
        {
            discard;
        }
    }
    out_var_SV_Target0 = _311 * _348;
}
