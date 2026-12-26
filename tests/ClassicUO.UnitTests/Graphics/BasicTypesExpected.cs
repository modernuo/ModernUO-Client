// SPDX-License-Identifier: BSD-2-Clause

namespace ClassicUO.UnitTests.Graphics
{
    /// <summary>
    /// The results of <see cref="BasicTypesCalculations"/> as float bits, recorded from FNA.dll 26.10 while the types still
    /// lived there. They are data: a changed line means changed behaviour, not a new expectation.
    /// </summary>
    internal static class BasicTypesExpected
    {
        internal const string Lines = @"
Ortho: 3abfe803 00000000 00000000 00000000 00000000 bb2ae3a1 00000000 00000000 00000000 00000000 b7800080 00000000 bf800000 3f800000 3f000080 3f800000
Camera: 3f169696 00000000 00000000 00000000 00000000 3f169696 00000000 00000000 00000000 00000000 3f800000 00000000 438c7879 431d8f10 00000000 3f800000
Camera.Invert: 3fd9999a 80000000 00000000 80000000 80000000 3fd9999a 80000000 00000000 00000000 80000000 3f800000 80000000 c3eecccf c385ecce 80000000 3f800000
Camera*Ortho: 3a61c5a8 00000000 00000000 00000000 00000000 bac90bcc 00000000 00000000 00000000 00000000 b7800080 00000000 bf16b2cf 3f16d2e6 3f000080 3f800000
Camera.Transform: 4402ad2d 43569e1f
Camera.Back: 435d1996 c2cde66a
Multiply: c01322d0 40340d1c c02d6041 3ddc91d4 40ea5604 bfca40b9 3e90e55f 40221e4f c0053f7c 40a2fd23 406e978c bfa71759 c284f5c2 4225322e c252851e c1519582
Multiply.Ref: 416e3d70 c18dae14 bf7d7098 3fa20c49 41906666 c1d43d71 4107d70a 3fb91687 c0dbd70a 41780000 c037ae16 beea7ef9 41d37ae1 c1c75c29 c1674fde 3fa14466
MultiplyScalar: 3ed0624e be849ba6 3de353f9 3b727bb3 3d978d50 3f33f7cf be6353f9 3c35dcc6 beaa7efa 3e178d50 3f59db23 bbf27bb3 40a2353f c102d4fe 3ffb020d 3ef645a1
Add: 3fb33334 3f800000 bfe66666 3f68f5c2 40600000 3fe66666 3dccccc8 3f90a3d7 c00ccccc 40533334 4039999a bed70a3e 41a66666 c1ae28f6 c0666664 40047ae1
Subtract: 3f4ccccd c019999a 40199999 bf63d70a c0466666 40000000 bfa66666 bf88f5c3 3ecccccc c0200000 3fd99999 3ec28f5c 40d33333 c1b370a4 41633333 3f07ae14
Divide: 406aaaaa bed2d2d2 be124925 3c360b61 3d783e10 c1980000 bf5b6db8 3cdf6b0d 3f313b14 3e0d3dcb 40755554 3d4ccccc 3ff6fc65 c285f07c bf18730f 3fd81a99
DivideScalar: 403e4531 bff22983 3f4f914c 3cdd67c8 3f0a60dd 40a45307 bfcf914c 3da60dd6 c01bacf9 3f8a60dd 40c6eb3e bd5d67c8 42141bad c26eeb3e 4165306f 4060dd67
Negate: bf8ccccd 3f333333 be99999a bc23d70a be4ccccd bff33333 3f19999a bcf5c28f 3f666666 becccccd c0133333 3ca3d70a c15b3333 41b0cccd c0a9999a bfa66666
Invert: 3f8048c7 3e62c39a bd2bbc33 bc5c9b77 3e097155 3ee20a62 3df44e64 bc19c514 3e92c602 3d58f2dd 3ecf3c58 3b3779b3 c1172e62 409e941e 3f51d29b 3f3d7b65
Invert.B: be81675d 3e4cd4e2 3e14da8f 3dae6cbd 3cefd387 3da45bef 3ea7eda5 3cb041a5 be02bec1 3e38534b 3db47acc bd7e801f 3f57965b 3e4e9655 beecba21 be5b2540
Determinant: 40f00885 42ed0954
Transpose: 3f8ccccd 3e4ccccd bf666666 415b3333 bf333333 3ff33333 3ecccccd c1b0cccd 3e99999a bf19999a 40133333 40a9999a 3c23d70a 3cf5c28f bca3d70a 3fa66666
Lerp: 3f4dd2f2 3e408318 bf16872a 3eadb8ba 3fac6a7f 3f947ae1 bdf3b64c 3eda0f91 bf8624dd 3fa9999a 3fd5e354 be247453 413420c4 c15cd07d 3d3c6a80 3f8d4c98
Orthographic: 3abfe803 00000000 00000000 00000000 00000000 3b2ae3a1 00000000 00000000 00000000 00000000 bc288f46 00000000 00000000 00000000 ba86d905 3f800000
Perspective: 3d4ccccd 00000000 00000000 00000000 00000000 3d888889 00000000 00000000 00000000 00000000 bf8021b6 bf800000 00000000 00000000 bdcd02bd 00000000
PerspectiveOffCenter: 3d70f0f1 00000000 00000000 00000000 00000000 3d9d89d9 00000000 00000000 3eb4b4b4 3eec4ec6 bf8021b6 bf800000 00000000 00000000 bdcd02bd 00000000
LookAt: bf3504f3 3f22d7f4 3e9e1d08 00000000 00000000 3edf9b2a bf664bad 00000000 bf3504f2 bf22d7f5 be9e1d09 00000000 40471f0b bfab97e6 c006237a 3f800000
World: bf7c6311 00000000 be2b6ec2 00000000 3e1caa92 3ecfe1a0 bf66a5c9 00000000 3d8b35a7 bf69f30e beccf28b 00000000 406ccccd bfa66666 3f333333 3f800000
FromQuaternion: 3e2f8ae8 3e924927 3f715f19 00000000 bef8af8f 3f5b6db6 be2f8afe 00000000 bf5b6db9 bedb6dbb 3e92491e 00000000 00000000 00000000 00000000 3f800000
TransformByQuaternion: 3e8af8a8 bed41d3e 3f9f15f3 3c23d70a bebfa266 3ff8af8a be9dfd13 3cf5c28f c0147ae2 bf66666c be851ece bca3d70a 4108a3d5 c18a6666 4191c291 3fa66666
Billboard: bf3504f3 00000000 bf3504f2 00000000 3f22d7f4 3edf9b2a bf22d7f5 00000000 3e9e1d08 bf664bad be9e1d09 00000000 406ccccd bfa66666 3f333333 3f800000
Shadow: 4114cccd bf9ae148 bf07ae15 00000000 3f4f5c28 bfd70a40 c098a3d7 00000000 be8a3d71 406851ed 412ccccd 00000000 40875c28 c2637ae1 c1c747ae 41135c29
Reflection: 3f7a5fa6 be4a8caa 3d870872 00000000 be4a8caa bf47bc7c 3f17e980 00000000 3d870872 3f17e980 3f4d5cd5 00000000 bf843845 c114bf4c 40465468 3f800000
Decompose: True
Decompose.Scale: 3fd9999c 3f19999a 4039999b
Decompose.Rotation: 3dad166f bf1773a1 3e81d0d4 3f42b938
Decompose.Translation: bf666666 4141999a 40a9999a
Vector2.Transform: 418c147b c1d947ae
Vector2.TransformNormal: 4073d70b c0a1eb84
Vector2.TransformQuaternion: 3fa202e8 bd6a0e24
Vector2.Normalize: 3f71869b bea9b888
Vector2.NormalizeZero: nan nan
Vector2.Lerp: 3fffbe77 406a1cad
Vector2.Reflect: c1f4dd2e 43e5f9dc
Vector2.Hermite: 3fe9aa2e 4097847c
Vector2.CatmullRom: bffe8552 41b70618
Vector2.SmoothStep: 4011b6e3 403622e5
Vector2.Barycentric: 3f9cc2f8 4004865a
Vector2.Scalars: 407afdb2 4176147b 4162ae5d 4348b853 c1987ae1
Vector3.Transform: 41870a3e c1d70a3d 410ccccd
Vector3.TransformNormal: 404b8520 c098f5c1 40600000
Vector3.TransformQuaternion: 3f2a6c30 beb6db61 407a54dc
Vector3.Cross: c175c290 c1a1eb85 422e6667
Vector3.Normalize: 3f6dc496 bea71484 3e33eeb6
Vector3.NormalizeZero: nan nan nan
Vector3.Lerp: 3fffbe77 406a1cad 4019ba5f
Vector3.Reflect: c1bf70a3 43b915c3 432368f6
Vector3.Hermite: 3fe9aa2e 4097847c 4035d593
Vector3.Divide: c0838e39 bddc0875 3e073eca
Vector3.Scalars: 407ef537 417deb85 416e5488 435de149 c1759999
Vector3.LandNormal: be9f928a be1fc4c8 3f6ff28d
Vector4.Transform: 41e9ae14 c23b147b 41591eb9 401d0e55
Vector4.TransformQuaternion: 3f2a6c34 beb6db62 407a54dc 3ff33333
Vector4.Normalize: 3f569bd1 be96ce5b 3e226813 3edc68ad
Vector4.Lerp: 3fffbe77 406a1cad 4019ba5f 3f947ae1
Vector4.Divide: 41200000 c060dd67 3ff22983 40a45307
Vector4.Scalars: 408d3c56 419bd70a 41707809 c178a3d6
Quaternion.Normalize: 3dad166e bf1773a0 3e81d0d3 3f42b93b
Quaternion.Multiply: bf5d3596 be8e34bc 3eadceac 3e7ccf85
Quaternion.Concatenate: 3dbd9ba4 3dfccf88 3f74e90a 3e7ccf85
Quaternion.Divide: 3f6d028e be1e01b2 be1e01b2 3e9e01b4
Quaternion.Inverse: bd924926 3f000001 be5b6db9 3f24924a
Quaternion.Lerp: be39db37 bebdcbef 3f05b406 3f3f0947
Quaternion.FromMatrix: bf0c378c 3e3af4ba 3f3af4ba 3ebaf4ba
Plane.Points: bf737cb9 be95703d bdce9d67 404d762d
Plane.Transform: 3d8582d8 bef5169c bf6024ce 404d762d
Frustum.Corner0: 40c13328 bf0e1127 3f98705d
Frustum.Corner1: 404d6195 bf0e104d bfd199db
Frustum.Corner2: 3fa67df4 bfeebce9 3e8aaad1
Frustum.Corner3: 40842234 bfeebcf2 40465a7b
Frustum.Corner4: 450e5bec 4434e200 43ef2777
Frustum.Corner5: c3ecf431 4434e207 c50e1588
Frustum.Corner6: c511b46b c409d2ee c3d07c6c
Frustum.Corner7: 43d2afb4 c409d2ff 4511fae0
Sphere: c1d5b4f8 42ac1650 41f77dc0 45180dd1
Box: c511b46b c409d2ff c50e1588 450e5bec 4434e207 4511fae0
Ray.Box: 00000000
MathHelper.Angles: 3f1692b3 429cfd8d bfc657e4 3fc657e4
MathHelper.Curves: 3feccccd 4009cb3e 401098c2 bdf9b3ee 3f8147ad
Color.Floats: fec47f19
Color.Vector4: 4c00ff19
Color.Times: 5e041c4a
Color.Lerp: ff95919d
Color.Premultiplied: 63051d4e
Color.PremultipliedVector: 68501f5e
Color.ToVector4: 3f49c9ca 3e9a9a9b 3d50d0d1 3ec6c6c7
";
    }
}
