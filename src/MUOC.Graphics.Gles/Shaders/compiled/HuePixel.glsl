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
    bool _101 = v2.z > 2.0;
    highp float _105;
    if (_101)
    {
        _105 = v2.z - 1.0;
    }
    else
    {
        _105 = v2.z;
    }
    bool _106 = _105 > 1.0;
    highp float _110;
    if (_106)
    {
        _110 = _105 - 1.0;
    }
    else
    {
        _110 = _105;
    }
    if (_110 == 0.0)
    {
        discard;
    }
    highp float _123;
    int _124;
    if (_98 >= 20)
    {
        _123 = (_91.x < 0.0199999995529651641845703125) ? 0.0 : v2.x;
        _124 = _98 - 20;
    }
    else
    {
        _123 = v2.x;
        _124 = _98;
    }
    bool _141;
    if (_124 != 1)
    {
        bool _134;
        if (_124 == 2)
        {
            _134 = _91.x == _91.y;
        }
        else
        {
            _134 = false;
        }
        bool _140;
        if (_134)
        {
            _140 = _91.x == _91.z;
        }
        else
        {
            _140 = false;
        }
        _141 = _140;
    }
    else
    {
        _141 = true;
    }
    highp vec4 _318;
    highp float _319;
    if (_141)
    {
        highp float _147 = fract(_123 * 0.0625);
        highp vec4 _158 = texture(Hues, vec2(clamp((_91.x * 0.0625) + _147, _147 + 0.0009765619761310517787933349609375, _147 + 0.0615234375), fract(_123 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
        _318 = vec4(_158.x, _158.y, _158.z, _91.w);
        _319 = _110;
    }
    else
    {
        highp vec4 _316;
        highp float _317;
        if (_124 == 3)
        {
            bool _170;
            if (_91.x <= 0.039999999105930328369140625)
            {
                _170 = _91.y > 0.039999999105930328369140625;
            }
            else
            {
                _170 = true;
            }
            bool _176;
            if (!_170)
            {
                _176 = _91.z > 0.039999999105930328369140625;
            }
            else
            {
                _176 = true;
            }
            highp vec4 _192;
            if (_176)
            {
                highp float _180 = fract(_123 * 0.0625);
                highp vec4 _190 = texture(Hues, vec2(clamp(0.0625 + _180, _180 + 0.0009765619761310517787933349609375, _180 + 0.0615234375), fract(_123 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
                _192 = vec4(_190.x, _190.y, _190.z, _91.w);
            }
            else
            {
                _192 = _91;
            }
            _316 = _192;
            _317 = _110;
        }
        else
        {
            highp vec4 _314;
            highp float _315;
            if (_124 == 4)
            {
                highp float _198 = fract(_123 * 0.0625);
                highp vec4 _208 = texture(Hues, vec2(clamp(0.0625 + _198, _198 + 0.0009765619761310517787933349609375, _198 + 0.0615234375), fract(_123 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
                _314 = vec4(_208.x, _208.y, _208.z, _91.w);
                _315 = _110;
            }
            else
            {
                highp vec4 _312;
                highp float _313;
                if (_124 == 5)
                {
                    highp vec3 _214 = normalize(vec3(0.0, 1.0, 1.0));
                    highp float _218 = max(dot(normalize(v1), _214), 0.0) * 0.5;
                    highp float _222 = _218 + (-0.35355341434478759765625);
                    highp vec3 _227 = _91.xyz * ((_218 + 0.5) + ((type_Uniforms[8].z * _222) - _222));
                    _312 = vec4(_227.x, _227.y, _227.z, _91.w);
                    _313 = _110;
                }
                else
                {
                    highp vec4 _310;
                    highp float _311;
                    if (_124 == 6)
                    {
                        highp float _235 = fract(_123 * 0.0625);
                        highp vec3 _248 = normalize(vec3(0.0, 1.0, 1.0));
                        highp float _252 = max(dot(normalize(v1), _248), 0.0) * 0.5;
                        highp float _256 = _252 + (-0.35355341434478759765625);
                        highp vec3 _260 = texture(Hues, vec2(clamp((_91.x * 0.0625) + _235, _235 + 0.0009765619761310517787933349609375, _235 + 0.0615234375), fract(_123 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875)).xyz * ((_252 + 0.5) + ((type_Uniforms[8].z * _256) - _256));
                        _310 = vec4(_260.x, _260.y, _260.z, _91.w);
                        _311 = _110;
                    }
                    else
                    {
                        highp vec4 _308;
                        highp float _309;
                        if (_124 == 7)
                        {
                            _308 = vec4(vec3(0.0).x, vec3(0.0).y, vec3(0.0).z, _91.w);
                            _309 = 1.0 - (_91.x * 1.5);
                        }
                        else
                        {
                            bool _270 = _124 == 8;
                            highp vec4 _306;
                            if (_270)
                            {
                                _306 = vec4(vec3(0.0).x, vec3(0.0).y, vec3(0.0).z, _91.w);
                            }
                            else
                            {
                                highp vec4 _305;
                                if (_124 == 9)
                                {
                                    highp vec4 _284 = texture(Lights, vec2(_91.x, (v2.x - 1.5) * 0.01587301678955554962158203125));
                                    _305 = vec4(_284.x, _284.y, _284.z, _91.w);
                                }
                                else
                                {
                                    highp vec4 _304;
                                    if (_124 == 10)
                                    {
                                        highp float _291 = fract(_123 * 0.0625);
                                        highp vec4 _302 = texture(Hues, vec2(clamp((_91.y * 0.0625) + _291, _291 + 0.0009765619761310517787933349609375, _291 + 0.0615234375), fract(_123 * 6.1034999816911295056343078613281e-05) * 1.00004661083221435546875));
                                        _304 = vec4(_302.x, _302.y, _302.z, _91.w);
                                    }
                                    else
                                    {
                                        _304 = _91;
                                    }
                                    _305 = _304;
                                }
                                _306 = _305;
                            }
                            _308 = _306;
                            _309 = _270 ? 0.4000000059604644775390625 : _110;
                        }
                        _310 = _308;
                        _311 = _309;
                    }
                    _312 = _310;
                    _313 = _311;
                }
                _314 = _312;
                _315 = _313;
            }
            _316 = _314;
            _317 = _315;
        }
        _318 = _316;
        _319 = _317;
    }
    bool _325;
    if (_106)
    {
        _325 = type_Uniforms[8].w > 0.0;
    }
    else
    {
        _325 = false;
    }
    highp float _399;
    if (_325)
    {
        highp vec2 _16 = (v3.xy * type_Uniforms[8].xy) * 0.5;
        highp float _17 = dot(_16, _16);
        highp float _337;
        if (_17 == 0.0)
        {
            _337 = 9.9999996802856924650656260769173e+37;
        }
        else
        {
            _337 = inversesqrt(_17);
        }
        highp float _342;
        if (_337 == 0.0)
        {
            _342 = 9.9999996802856924650656260769173e+37;
        }
        else
        {
            _342 = 1.0 / _337;
        }
        highp float _19 = -0.85000002384185791015625;
        highp float _20 = _342 * type_Uniforms[10].z + _19;
        bool _349;
        if (_20 < 0.0)
        {
            _349 = !_101;
        }
        else
        {
            _349 = false;
        }
        if (_349)
        {
            discard;
        }
        highp float _363;
        if ((_342 * type_Uniforms[10].z + (-1.0)) < 0.0)
        {
            highp float _22 = _20 * 6.666666507720947265625;
            highp float _24 = _22 * (_22 * _22);
            highp float _358;
            if (_101)
            {
                _358 = max(_24, 0.4000000059604644775390625);
            }
            else
            {
                _358 = _24;
            }
            if ((_319 * _358 + (-0.0199999995529651641845703125)) < 0.0)
            {
                discard;
            }
            _363 = _319 * _358;
        }
        else
        {
            _363 = _319;
        }
        _399 = _363;
    }
    else
    {
        bool _369;
        if (_106)
        {
            _369 = type_Uniforms[8].w < 0.0;
        }
        else
        {
            _369 = false;
        }
        highp float _398;
        if (_369)
        {
            highp float _384 = min(length(((v3.xy * type_Uniforms[8].xy) * 0.5) - type_Uniforms[9].xy) * type_Uniforms[10].z, 1.0);
            highp float _389 = floor(((_384 * _384) * _384) * 255.0) * 0.0039215688593685626983642578125;
            highp float _393;
            if (_101)
            {
                _393 = max(_389, 0.4000000059604644775390625);
            }
            else
            {
                _393 = _389;
            }
            if (_393 == 0.0)
            {
                discard;
            }
            _398 = _319 * _393;
        }
        else
        {
            _398 = _319;
        }
        _399 = _398;
    }
    if (_124 == 11)
    {
        highp vec2 _413 = (fract(floor(((v3.xy * 0.5) + vec2(0.5)) * type_Uniforms[8].xy) * 0.25) * 4.0) * 0.5;
        highp vec2 _415 = fract(_413) * 2.0;
        highp vec2 _416 = floor(_413);
        highp float _418 = _415.y;
        highp float _425 = _416.y;
        if ((_399 * 16.0) <= ((((4.0 * ((2.0 * abs(_415.x - _418)) + _418)) + (2.0 * abs(_416.x - _425))) + _425) + 0.5))
        {
            discard;
        }
    }
    out_var_SV_Target0 = _318 * _399;
}
