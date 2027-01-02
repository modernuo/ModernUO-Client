namespace Uo.Pack;

/// <summary>
/// The stock season replacements, the one copy. Spring, fall and desolation are the EA client's; it has none in winter without the
/// newer art, so that is ClassicUO's, without the three graphics that block or not unlike the map's (<see cref="Replaced"/>): the client writes them to a new Data/Client/seasons.txt, and the
/// converter seeds the pack's season table (render/seasons.bin) from them. One line per row, in seasons.txt's form.
/// </summary>
public static class SeasonDefaults
{
    public const string Mappings = """
spring,static,0x0CA7,0x0C84
spring,static,0x0CAC,0x0C46
spring,static,0x0CAD,0x0C48
spring,static,0x0CAE,0x0C4A
spring,static,0x0CB5,0x0C4A
spring,static,0x0CAF,0x0C4E
spring,static,0x0CB0,0x0C4D
spring,static,0x0CB6,0x0D2B
spring,static,0x0D0D,0x0D2B
spring,static,0x0D14,0x0D2B
spring,static,0x0D0C,0x0D29
spring,static,0x0D0E,0x0CBE
spring,static,0x0D0F,0x0CBF
spring,static,0x0D10,0x0CC0
spring,static,0x0D11,0x0C87
spring,static,0x0D12,0x0C38
spring,static,0x0D13,0x0D2F
fall,static,0x0CD1,0x0CD2
fall,static,0x0CD4,0x0CD5
fall,static,0x0CDB,0x0CDC
fall,static,0x0CDE,0x0CDF
fall,static,0x0CE1,0x0CE2
fall,static,0x0CE4,0x0CE5
fall,static,0x0CE7,0x0CE8
fall,static,0x0D95,0x0D97
fall,static,0x0D99,0x0D9B
fall,static,0x0CCE,0x0CCF
fall,static,0x0CE9,0x0D3F
fall,static,0x0C9E,0x0D3F
fall,static,0x0CEA,0x0D40
fall,static,0x0C84,0x1B22
fall,static,0x0CB0,0x1B22
fall,static,0x0C8B,0x0CC6
fall,static,0x0C8C,0x0CC6
fall,static,0x0C8D,0x0CC6
fall,static,0x0C8E,0x0CC6
fall,static,0x0CA7,0x0C48
fall,static,0x0CAC,0x1B1F
fall,static,0x0CAD,0x1B20
fall,static,0x0CAE,0x1B21
fall,static,0x0CAF,0x0D0D
fall,static,0x0CB5,0x0D10
fall,static,0x0CB6,0x0D2B
fall,static,0x0CC7,0x0C4E
winter,static,0x0CA7,0x0CC6
winter,static,0x0CAD,0x0D33
winter,static,0x0CAE,0x0D33
winter,static,0x0CB5,0x0D33
winter,static,0x0CAF,0x17CD
winter,static,0x0C87,0x17CD
winter,static,0x0C89,0x17CD
winter,static,0x0D16,0x17CD
winter,static,0x0D17,0x17CD
winter,static,0x0D32,0x17CD
winter,static,0x0D33,0x17CD
winter,static,0x0CB0,0x17CD
winter,static,0x0C8E,0x1B8D
winter,static,0x0C46,0x1B9D
winter,static,0x0C49,0x1B9D
winter,static,0x0C45,0x1B9C
winter,static,0x0C48,0x1B9C
winter,static,0x0CBF,0x1B9C
winter,static,0x0C4E,0x1B9C
winter,static,0x0D2B,0x1B9C
winter,static,0x0C85,0x1B9C
winter,static,0x0D15,0x1B9C
winter,static,0x0D29,0x1B9C
winter,static,0x0CB1,0x17CD
winter,static,0x0CB2,0x17CD
winter,static,0x0CB3,0x17CD
winter,static,0x0CB4,0x17CD
winter,static,0x0CB7,0x17CD
winter,static,0x0CC5,0x17CD
winter,static,0x0D0C,0x17CD
winter,static,0x0CB6,0x17CD
winter,static,0x0C37,0x1B1F
winter,static,0x0C38,0x1B1F
winter,static,0x0C47,0x1B1F
winter,static,0x0C4A,0x1B1F
winter,static,0x0C4B,0x1B1F
winter,static,0x0C4D,0x1B1F
winter,static,0x0C8C,0x1B1F
winter,static,0x0D2F,0x1B1F
winter,static,0x0C8D,0x1B22
winter,static,0x0C93,0x1B22
winter,static,0x0C94,0x1B22
winter,static,0x0C98,0x1B22
winter,static,0x0C9F,0x1B22
winter,static,0x0CA0,0x1B22
winter,static,0x0CA1,0x1B22
winter,static,0x0CA2,0x1B22
winter,static,0x0CA3,0x1BAE
winter,static,0x0CA4,0x1BAE
winter,static,0x0D0D,0x1BAE
winter,static,0x0D0E,0x1BAE
winter,static,0x0D10,0x1BAE
winter,static,0x0D12,0x1BAE
winter,static,0x0D13,0x1BAE
winter,static,0x0D18,0x1BAE
winter,static,0x0D19,0x1BAE
winter,static,0x0D2D,0x1BAE
winter,static,0x0CC7,0x1B20
winter,static,0x0C84,0x1B84
winter,static,0x0C8B,0x1B84
winter,static,0x0C9E,0x0CCA
winter,static,0x33A1,0x17CD
winter,static,0x33A2,0x17CD
winter,static,0x33A3,0x17CD
winter,static,0x33A4,0x17CD
winter,static,0x33A6,0x17CD
winter,static,0x33AB,0x17CD
winter,landtile,196,282
winter,landtile,197,283
winter,landtile,198,284
winter,landtile,199,285
winter,landtile,248,282
winter,landtile,249,283
winter,landtile,250,284
winter,landtile,251,285
winter,landtile,349,937
winter,landtile,350,940
winter,landtile,351,938
winter,landtile,352,939
winter,landtile,200,282
winter,landtile,201,283
winter,landtile,202,284
winter,landtile,203,285
winter,landtile,204,282
winter,landtile,205,283
winter,landtile,206,284
winter,landtile,207,285
winter,landtile,208,282
winter,landtile,209,283
winter,landtile,210,284
winter,landtile,211,285
winter,landtile,212,282
winter,landtile,213,283
winter,landtile,214,284
winter,landtile,215,285
winter,landtile,216,282
winter,landtile,217,283
winter,landtile,218,284
winter,landtile,219,285
winter,landtile,1697,282
winter,landtile,1698,283
winter,landtile,1699,284
winter,landtile,1700,285
winter,landtile,1711,282
winter,landtile,1712,283
winter,landtile,1713,284
winter,landtile,1714,285
winter,landtile,1715,282
winter,landtile,1716,283
winter,landtile,1717,284
winter,landtile,1718,285
winter,landtile,1719,282
winter,landtile,1720,283
winter,landtile,1721,284
winter,landtile,1722,285
winter,landtile,1723,282
winter,landtile,1724,283
winter,landtile,1725,284
winter,landtile,1726,285
winter,landtile,1727,282
winter,landtile,1728,283
winter,landtile,1729,284
winter,landtile,1730,285
winter,landtile,332,932
winter,landtile,333,929
winter,landtile,334,930
winter,landtile,335,931
winter,landtile,353,908
winter,landtile,354,907
winter,landtile,355,905
winter,landtile,356,906
winter,landtile,357,904
winter,landtile,358,903
winter,landtile,359,902
winter,landtile,360,901
winter,landtile,361,912
winter,landtile,362,911
winter,landtile,363,909
winter,landtile,364,910
winter,landtile,369,916
winter,landtile,370,915
winter,landtile,371,914
winter,landtile,372,913
winter,landtile,1351,917
winter,landtile,1352,918
winter,landtile,1353,919
winter,landtile,1354,920
winter,landtile,1355,921
winter,landtile,1356,922
winter,landtile,1357,923
winter,landtile,1358,924
winter,landtile,1359,925
winter,landtile,1360,927
winter,landtile,1361,928
winter,landtile,1362,930
winter,landtile,1363,933
winter,landtile,1364,934
winter,landtile,1365,935
winter,landtile,1366,936
winter,landtile,804,931
winter,landtile,805,929
winter,landtile,806,926
winter,landtile,807,925
winter,landtile,808,932
winter,landtile,809,930
winter,landtile,810,928
winter,landtile,811,927
winter,landtile,812,919
winter,landtile,813,920
winter,landtile,814,917
winter,landtile,815,921
winter,landtile,3,282
winter,landtile,4,283
winter,landtile,5,284
winter,landtile,6,285
winter,landtile,121,910
winter,landtile,122,909
winter,landtile,123,912
winter,landtile,124,911
winter,landtile,125,906
winter,landtile,126,905
winter,landtile,130,908
winter,landtile,131,907
winter,landtile,133,904
winter,landtile,134,904
winter,landtile,135,903
winter,landtile,136,903
winter,landtile,137,902
winter,landtile,138,902
winter,landtile,139,901
winter,landtile,140,901
winter,landtile,871,917
winter,landtile,872,918
winter,landtile,873,919
winter,landtile,874,920
winter,landtile,875,921
winter,landtile,876,922
winter,landtile,877,923
winter,landtile,878,924
winter,landtile,879,925
winter,landtile,880,926
winter,landtile,881,927
winter,landtile,882,928
winter,landtile,883,929
winter,landtile,884,930
winter,landtile,885,931
winter,landtile,886,932
winter,landtile,887,933
winter,landtile,888,934
winter,landtile,889,935
winter,landtile,890,936
winter,landtile,891,937
winter,landtile,892,938
winter,landtile,893,939
winter,landtile,894,940
winter,landtile,365,916
winter,landtile,366,915
winter,landtile,367,913
winter,landtile,368,914
winter,landtile,236,278
winter,landtile,237,279
winter,landtile,238,276
winter,landtile,239,277
winter,landtile,240,305
winter,landtile,241,302
winter,landtile,242,303
winter,landtile,243,304
winter,landtile,244,272
winter,landtile,245,273
winter,landtile,246,274
winter,landtile,247,275
winter,landtile,561,268
winter,landtile,562,269
winter,landtile,563,270
winter,landtile,564,271
winter,landtile,565,272
winter,landtile,566,273
winter,landtile,567,274
winter,landtile,568,275
winter,landtile,569,276
winter,landtile,570,277
winter,landtile,571,278
winter,landtile,572,279
winter,landtile,573,1861
winter,landtile,574,1862
winter,landtile,575,1863
winter,landtile,576,1864
winter,landtile,577,1865
winter,landtile,578,1866
winter,landtile,579,1867
winter,landtile,1741,1868
winter,landtile,1742,1869
winter,landtile,1743,1870
winter,landtile,1744,1871
winter,landtile,1745,1872
winter,landtile,1746,1873
winter,landtile,1747,1874
winter,landtile,1748,1875
winter,landtile,1749,1876
winter,landtile,1750,1877
winter,landtile,1751,1878
winter,landtile,1752,1879
winter,landtile,1753,1880
winter,landtile,1754,1881
winter,landtile,1755,1882
winter,landtile,1756,1883
winter,landtile,1757,1884
winter,landtile,1758,282
winter,landtile,1759,283
winter,landtile,1760,284
winter,landtile,1761,285
winter,landtile,26,379
winter,landtile,27,378
winter,landtile,28,377
winter,landtile,29,380
winter,landtile,30,381
winter,landtile,31,382
winter,landtile,32,383
winter,landtile,33,384
winter,landtile,34,385
winter,landtile,35,386
winter,landtile,36,387
winter,landtile,37,388
winter,landtile,38,389
winter,landtile,39,390
winter,landtile,40,391
winter,landtile,41,392
winter,landtile,42,393
winter,landtile,43,394
winter,landtile,44,387
winter,landtile,45,388
winter,landtile,46,383
winter,landtile,47,380
winter,landtile,48,383
winter,landtile,49,378
winter,landtile,50,379
winter,landtile,141,379
winter,landtile,142,386
winter,landtile,143,385
winter,landtile,144,393
winter,landtile,145,378
winter,landtile,146,387
winter,landtile,147,391
winter,landtile,148,392
winter,landtile,149,377
winter,landtile,150,379
winter,landtile,151,383
winter,landtile,152,380
winter,landtile,153,387
winter,landtile,154,388
winter,landtile,155,393
winter,landtile,156,391
winter,landtile,157,387
winter,landtile,158,385
winter,landtile,159,385
winter,landtile,160,389
winter,landtile,161,379
winter,landtile,162,384
winter,landtile,163,380
winter,landtile,164,379
winter,landtile,165,378
winter,landtile,166,378
winter,landtile,167,394
winter,landtile,1521,282
winter,landtile,1522,283
winter,landtile,1523,284
winter,landtile,1524,285
winter,landtile,1529,282
winter,landtile,1530,283
winter,landtile,1531,284
winter,landtile,1532,285
winter,landtile,1533,282
winter,landtile,1534,283
winter,landtile,1535,284
winter,landtile,1536,285
winter,landtile,1537,282
winter,landtile,1538,283
winter,landtile,1539,284
winter,landtile,1540,285
winter,landtile,741,379
winter,landtile,742,385
winter,landtile,743,389
winter,landtile,744,393
winter,landtile,745,378
winter,landtile,746,384
winter,landtile,747,388
winter,landtile,748,392
winter,landtile,749,377
winter,landtile,750,385
winter,landtile,751,383
winter,landtile,752,380
winter,landtile,753,391
winter,landtile,754,388
winter,landtile,755,385
winter,landtile,756,384
winter,landtile,757,391
winter,landtile,758,379
winter,landtile,759,393
winter,landtile,760,383
winter,landtile,761,385
winter,landtile,762,391
winter,landtile,763,391
winter,landtile,764,379
winter,landtile,765,384
winter,landtile,766,384
winter,landtile,767,379
winter,landtile,9,282
winter,landtile,10,283
winter,landtile,11,284
winter,landtile,12,285
winter,landtile,13,282
winter,landtile,14,283
winter,landtile,15,284
winter,landtile,16,285
winter,landtile,17,282
winter,landtile,18,283
winter,landtile,19,284
winter,landtile,20,285
winter,landtile,21,282
desolation,static,0x1B7E,0x1E34
desolation,static,0x0D2B,0x1B15
desolation,static,0x0D11,0x122B
desolation,static,0x0D14,0x122B
desolation,static,0x0D17,0x122B
desolation,static,0x0D16,0x1B8D
desolation,static,0x0CB9,0x1B8D
desolation,static,0x0CBA,0x1B8D
desolation,static,0x0CBB,0x1B8D
desolation,static,0x0CBC,0x1B8D
desolation,static,0x0CBD,0x1B8D
desolation,static,0x0CBE,0x1B8D
desolation,static,0x0CC7,0x1B0D
desolation,static,0x0CE9,0x0ED7
desolation,static,0x0CEA,0x0D3F
desolation,static,0x0D0F,0x1B1C
desolation,static,0x0CB8,0x1CEA
desolation,static,0x0C84,0x1B84
desolation,static,0x0C8B,0x1B84
desolation,static,0x0C9E,0x1182
desolation,static,0x0CAD,0x1AE1
desolation,static,0x0C4C,0x1B16
desolation,static,0x0C8E,0x1B8D
desolation,static,0x0C99,0x1B8D
desolation,static,0x0CAC,0x1B8D
desolation,static,0x0C46,0x1B9D
desolation,static,0x0C49,0x1B9D
desolation,static,0x0CB6,0x1B9D
desolation,static,0x0C45,0x1B9C
desolation,static,0x0C48,0x1B9C
desolation,static,0x0C4E,0x1B9C
desolation,static,0x0C85,0x1B9C
desolation,static,0x0CA7,0x1B9C
desolation,static,0x0CAE,0x1B9C
desolation,static,0x0CAF,0x1B9C
desolation,static,0x0CB5,0x1B9C
desolation,static,0x0D15,0x1B9C
desolation,static,0x0D29,0x1B9C
desolation,static,0x0C37,0x1BAE
desolation,static,0x0C38,0x1BAE
desolation,static,0x0C47,0x1BAE
desolation,static,0x0C4A,0x1BAE
desolation,static,0x0C4B,0x1BAE
desolation,static,0x0C4D,0x1BAE
desolation,static,0x0C8C,0x1BAE
desolation,static,0x0C8D,0x1BAE
desolation,static,0x0C93,0x1BAE
desolation,static,0x0C94,0x1BAE
desolation,static,0x0C98,0x1BAE
desolation,static,0x0C9F,0x1BAE
desolation,static,0x0CA0,0x1BAE
desolation,static,0x0CA1,0x1BAE
desolation,static,0x0CA2,0x1BAE
desolation,static,0x0CA3,0x1BAE
desolation,static,0x0CA4,0x1BAE
desolation,static,0x0CB0,0x1BAE
desolation,static,0x0CB1,0x1BAE
desolation,static,0x0CB2,0x1BAE
desolation,static,0x0CB3,0x1BAE
desolation,static,0x0CB4,0x1BAE
desolation,static,0x0CB7,0x1BAE
desolation,static,0x0CC5,0x1BAE
desolation,static,0x0D0C,0x1BAE
desolation,static,0x0D0D,0x1BAE
desolation,static,0x0D0E,0x1BAE
desolation,static,0x0D10,0x1BAE
desolation,static,0x0D12,0x1BAE
desolation,static,0x0D13,0x1BAE
desolation,static,0x0D18,0x1BAE
desolation,static,0x0D19,0x1BAE
desolation,static,0x0D2D,0x1BAE
desolation,static,0x0D2F,0x1BAE
""";

    /// <summary>
    /// Rows that <see cref="Mappings"/> had before, which every older seasons.txt and pack still has, and what they are now
    /// (the same graphic: nothing). Spring had two flowers mixed up. ClassicUO's winter draws a sapling, a small palm and a
    /// fallen branch as something that blocks or not unlike what is on the map.
    /// </summary>
    public static readonly (byte Season, ushort Graphic, ushort Replacement, ushort Now)[] Replaced =
    [
        (0, 0x0CAE, 0x0CB5, 0x0C4A), (0, 0x0C4A, 0x0CB5, 0x0C4A),
        (3, 0x0CE9, 0x0CCA, 0x0CE9), (3, 0x0C99, 0x1B8D, 0x0C99), (3, 0x0CAC, 0x0D3D, 0x0CAC)
    ];

    /// <summary>The fall leaves and flowers that the EA client stopped replacing with 7.0.114.</summary>
    public static ReadOnlySpan<ushort> FallBefore701140 =>
        [0x0C84, 0x0C8B, 0x0C8E, 0x0CCE, 0x0CD1, 0x0CD4, 0x0CDB, 0x0CDE, 0x0CE1, 0x0CE4, 0x0CE7];

    /// <summary>Season 5, new in 7.0.114: desolation with these trees burnt.</summary>
    public static readonly (ushort Graphic, ushort Replacement)[] BurntTrees =
    [
        (0x0C9E, 0xA70A), (0x0CCD, 0xA70B), (0x0CD0, 0xA70C), (0x0CD3, 0xA70D), (0x0CD6, 0xA708),
        (0x0CD8, 0xA709), (0x0CDA, 0xA70E), (0x0CDD, 0xA70F), (0x0CE0, 0xA710), (0x0CE3, 0xA711),
        (0x0CE6, 0xA712), (0x0CF8, 0xA713), (0x0CFB, 0xA714), (0x0CFE, 0xA715), (0x0D01, 0xA716)
    ];

    /// <summary>The land of season 5, with the newer season art: first and last graphic, and the replacement of the first.</summary>
    public const string BurntLand = """
3,6,13000 9,21,13802 27,27,13954 28,28,14438 29,29,13947 30,31,13968 32,32,13948 33,33,13955
34,35,13925 36,37,13956 38,39,13927 40,41,13958 42,43,13929 44,44,13960 45,45,13970 46,48,13949
49,49,13961 50,50,13931 51,62,13569 68,68,13962 69,70,13932 71,71,13963 72,72,13952 73,74,13971
75,75,13953 117,124,13204 125,126,13004 130,131,13006 133,140,13212 141,144,13973 145,148,14040 149,149,14030
150,150,13977 151,152,14031 153,154,14044 155,155,13978 156,157,14046 158,161,13979 162,163,14048 164,164,13983
165,166,14050 167,167,13984 172,175,13397 176,179,13008 182,182,13401 185,185,13402 188,191,13403 192,195,13012
196,215,13117 216,219,13016 224,227,13220 232,235,13224 236,239,13496 240,243,13137 244,247,13500 248,251,13141
252,255,13504 256,259,13407 260,263,13508 264,267,13411 268,271,13654 272,275,13512 276,279,13658 282,285,13662
332,335,13145 336,348,13815 349,356,13149 357,372,13228 377,377,14110 378,378,14096 379,379,14115 380,380,14111
381,382,14130 383,383,14112 384,384,14116 385,386,14097 387,388,14117 389,390,14099 391,392,14119 393,394,14101
420,423,13020 424,427,13581 433,434,13024 476,479,13244 480,483,13784 484,487,13248 492,499,13252 561,564,13026
565,579,13516 581,585,13788 622,629,13260 630,637,13415 638,641,13268 642,645,13585 646,649,13423 650,653,13589
658,661,13427 720,720,13964 721,722,13934 723,724,13965 725,726,13936 727,727,13967 741,744,13985 745,748,14052
749,749,14033 750,750,13989 751,752,14034 753,754,14056 755,755,13990 756,757,14058 758,761,13991 762,763,14060
764,764,13995 765,766,14062 767,767,13996 771,771,13997 772,772,14064 773,773,14036 774,774,14132 775,776,14140
777,777,14133 778,779,14121 780,781,14103 782,782,14123 783,784,14105 785,786,14124 787,788,14107 789,789,14126
790,790,14142 791,792,14135 793,793,14143 794,794,14137 795,796,14144 797,797,14138 798,798,14146 799,799,14139
804,811,13157 812,815,13272 821,824,13276 825,828,13593 829,844,13280 845,852,13597 853,856,13296 871,878,13300
879,886,13030 887,890,13308 891,894,13038 901,904,13312 905,908,13666 909,924,13316 925,932,13670 933,936,13332
937,940,13678 951,958,13605 959,966,13042 971,974,13050 1001,1004,13731 1014,1025,13735 1026,1029,13336 1110,1117,13846
1118,1135,13828 1136,1145,13854 1351,1358,13340 1359,1362,13165 1363,1366,13348 1367,1378,13864 1401,1408,13054 1409,1416,13431
1417,1420,13062 1421,1424,13439 1431,1438,13352 1439,1446,13443 1447,1466,13613 1471,1474,13682 1475,1478,13360 1479,1494,13686
1495,1502,13066 1503,1506,13702 1507,1510,13074 1521,1540,13451 1541,1544,13169 1545,1552,13471 1553,1556,13173 1557,1560,13479
1571,1586,13364 1587,1590,13793 1591,1594,13380 1595,1598,13797 1611,1618,13633 1619,1622,13177 1623,1626,13641 1627,1634,13181
1635,1642,13645 1643,1646,13189 1661,1664,13747 1665,1668,13078 1669,1684,13751 1685,1692,13082 1693,1696,13767 1697,1700,13090
1711,1716,13193 1717,1722,13094 1723,1726,13199 1727,1730,13100 1741,1745,13531 1746,1753,13104 1758,1761,13112 1801,1820,13536
1831,1842,13556 1843,1850,13483 1855,1858,13491 1861,1880,13706 1885,1888,13726 1901,1901,14127 1902,1902,14134 1903,1904,14113
1905,1906,14128 1907,1907,14109 1911,1914,13998 1915,1918,14065 1919,1919,14037 1920,1920,14002 1921,1922,14038 1923,1923,14069
1924,1924,14003 1925,1925,14070 1926,1926,14004 1927,1927,14071 1928,1931,14005 1932,1933,14072 1934,1934,14009 1935,1936,14074
1937,1937,14010 1946,1953,13771 1954,1961,13384 1962,1965,13779 1966,1969,13392 2444,2445,14011 2446,2451,14076 2452,2452,14013
2453,2453,13876 2454,2457,14014 2458,2461,14082 2462,2463,14018 2476,2477,14020 2478,2483,14086 2484,2489,14022 2490,2493,14092
2494,2495,14028 2500,2539,14155 10001,10001,13116 10002,10002,13396 10003,10003,13495 10004,10004,13203 10006,10006,13568 10007,10007,13653
10008,10008,13730 10009,10009,13783 10013,10013,13801 11836,11871,14307 15088,15090,14298 15809,15810,14343 15811,15834,14195 15835,15836,14345
15837,15837,14219 15838,15848,14347 15853,15869,14220 15882,15917,14237 15930,15941,14273 16209,16220,13877 16270,16271,13889 16274,16307,13891
""";
}
