// src/Gordian.Core/Resources/Tables/ZoneMapFiles.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;
using Gordian.Core.Resources.Containers;
using Gordian.Core.Resources.Graphics;
using Gordian.Core.World.Collision;

namespace Gordian.Core.Resources.Tables
{
    /// <summary>
    /// The zone maps the Map window shows (#23): one DAT per map, holding a 512 x 512 texture (Section 0x20, named
    /// <c>m_ZZZ_FF</c> after the zone id and the map's number, e.g. <c>menumap m_231_00</c> for Northern San d'Oria) and a
    /// one-part element group (Section 0x31) that places it. xi-tools (<c>docs/dat_index.md</c>, <c>docs/dats.md</c>) says
    /// only that ROM/17-18 and ROM/284-286 hold zone maps; the files below were found by reading every 255-270 KB DAT of the
    /// retail install (2026-10-24) and keeping those whose texture is named <c>..m_ZZZ_FF</c>: 683 maps of 246 zones in
    /// ROM/17, 18, 169, 242, 254, 258, 267, 282-286, 292, 293, 302, 307, 311, 316, 318, 333, 337 and 342. **Beyond xi-tools:** the name pattern, the
    /// folders past 286 and that the expansion folders re-ship 21 base maps (ROM/282-285 copies of ROM/17-18 files; the later
    /// copy is listed, unverified which one retail reads). <c>m_000_00</c> placeholders and the <c>eventmap</c> files of
    /// ROM/303-311 are left out, and so are a zone's "Dummy Map" / "NO MAP" placeholders when it has real maps. Which map is
    /// the player's floor is not in these files but in the zone's collision (<see cref="FloorOf(int, ZoneCollisionMesh?, Vector3)"/>,
    /// #481); the world-to-map scale is <see cref="ZoneMapProjection"/>'s.
    /// </summary>
    public static class ZoneMapFiles
    {
        /// <summary>(zone id, map number, ROM folder, file) for every map, sorted by zone then map.</summary>
        private static readonly (short Zone, byte Map, short Folder, byte File)[] Maps =
        {
            (1, 0, 284, 2), (2, 0, 283, 75), (2, 1, 284, 0), (2, 2, 284, 1), (3, 0, 284, 3), (4, 1, 283, 76), (4, 2, 283, 77), (5, 0, 283, 78),
            (7, 0, 283, 79), (9, 1, 283, 80), (9, 2, 283, 81), (9, 3, 283, 82), (9, 4, 283, 83), (9, 5, 283, 84), (9, 6, 283, 85), (9, 7, 283, 86),
            (9, 8, 283, 87), (9, 9, 283, 88), (9, 10, 283, 89), (9, 11, 283, 90), (9, 12, 283, 91), (9, 13, 283, 92), (9, 14, 283, 93), (9, 15, 283, 94),
            (9, 16, 283, 95), (11, 0, 283, 96), (12, 0, 283, 97), (14, 1, 283, 98), (14, 2, 283, 99), (14, 3, 283, 100), (15, 0, 242, 60), (16, 0, 283, 101),
            (18, 0, 283, 102), (20, 0, 283, 103), (22, 0, 283, 104), (24, 0, 283, 105), (25, 0, 283, 106), (26, 1, 283, 107), (26, 2, 283, 108), (26, 3, 283, 109),
            (27, 1, 283, 110), (27, 2, 283, 111), (27, 3, 283, 125), (28, 1, 283, 112), (28, 2, 283, 113), (29, 1, 283, 114), (29, 2, 283, 115), (30, 1, 283, 116),
            (30, 2, 283, 117), (32, 1, 283, 126), (33, 0, 283, 118), (34, 1, 283, 127), (34, 15, 283, 119), (34, 16, 283, 120), (35, 1, 283, 121), (35, 2, 283, 122),
            (35, 3, 283, 123), (35, 4, 283, 124), (39, 0, 267, 118), (40, 0, 267, 119), (41, 0, 267, 120), (42, 1, 267, 121), (42, 2, 267, 122), (42, 3, 267, 123),
            (43, 1, 284, 4), (44, 1, 284, 5), (44, 2, 284, 6), (45, 0, 242, 61), (46, 0, 284, 15), (47, 0, 284, 16), (48, 0, 284, 17), (50, 0, 284, 18),
            (50, 1, 169, 9), (51, 0, 284, 19), (52, 1, 284, 20), (52, 2, 284, 21), (53, 0, 284, 22), (54, 1, 284, 23), (54, 2, 284, 24), (54, 3, 284, 25),
            (54, 4, 284, 118), (54, 5, 284, 119), (54, 6, 284, 120), (54, 7, 284, 121), (54, 8, 284, 122), (54, 9, 284, 123), (54, 10, 284, 124), (54, 11, 284, 125),
            (55, 1, 284, 26), (55, 2, 284, 27), (55, 3, 284, 28), (55, 4, 284, 29), (55, 5, 284, 30), (55, 6, 284, 31), (55, 7, 284, 32), (55, 8, 284, 33),
            (55, 9, 284, 34), (55, 10, 284, 35), (56, 1, 284, 36), (56, 2, 284, 37), (56, 3, 284, 38), (56, 4, 284, 39), (56, 5, 284, 40), (56, 6, 284, 41),
            (56, 7, 284, 42), (56, 8, 284, 43), (56, 9, 284, 44), (56, 10, 284, 45), (58, 0, 284, 46), (59, 0, 284, 47), (61, 0, 284, 48), (62, 1, 284, 49),
            (62, 2, 284, 50), (62, 3, 284, 127), (62, 4, 285, 7), (63, 1, 284, 51), (63, 2, 284, 52), (63, 3, 284, 53), (63, 4, 284, 54), (63, 5, 284, 55),
            (63, 6, 284, 56), (63, 7, 284, 57), (63, 8, 284, 58), (63, 9, 284, 59), (63, 10, 284, 60), (65, 1, 284, 61), (65, 2, 284, 62), (65, 3, 284, 126),
            (66, 1, 284, 63), (66, 2, 284, 64), (66, 3, 284, 65), (66, 4, 284, 66), (66, 5, 284, 67), (66, 6, 284, 68), (66, 7, 284, 69), (66, 8, 284, 70),
            (66, 9, 284, 71), (66, 10, 284, 72), (68, 1, 284, 73), (68, 2, 284, 74), (68, 3, 284, 75), (68, 4, 284, 76), (68, 5, 284, 77), (68, 6, 284, 78),
            (68, 7, 284, 79), (69, 1, 284, 80), (69, 2, 284, 81), (69, 3, 284, 82), (69, 4, 284, 83), (69, 5, 284, 84), (69, 6, 284, 85), (69, 7, 284, 86),
            (69, 8, 284, 87), (69, 9, 284, 88), (69, 10, 284, 89), (70, 1, 284, 90), (70, 2, 284, 91), (70, 3, 284, 92), (70, 4, 284, 93), (70, 5, 284, 94),
            (70, 6, 284, 95), (70, 7, 284, 96), (71, 1, 284, 97), (71, 2, 284, 98), (72, 1, 284, 99), (72, 2, 284, 100), (72, 3, 284, 101), (72, 4, 284, 102),
            (72, 5, 284, 103), (72, 6, 285, 0), (72, 7, 285, 1), (72, 8, 285, 2), (72, 9, 285, 3), (72, 10, 285, 4), (72, 11, 285, 5), (72, 12, 285, 6),
            (73, 1, 285, 8), (73, 2, 285, 9), (73, 3, 285, 10), (73, 4, 285, 11), (73, 5, 285, 12), (73, 6, 285, 13), (73, 7, 285, 14), (74, 1, 285, 15),
            (74, 2, 285, 16), (74, 3, 285, 17), (74, 4, 285, 18), (74, 5, 285, 19), (74, 6, 285, 20), (74, 7, 285, 21), (75, 1, 285, 22), (75, 2, 285, 23),
            (75, 3, 285, 24), (75, 4, 285, 25), (75, 5, 285, 26), (76, 1, 285, 27), (76, 2, 285, 28), (76, 3, 285, 29), (76, 4, 285, 30), (76, 5, 285, 31),
            (77, 1, 284, 104), (77, 2, 284, 105), (77, 3, 284, 106), (77, 4, 284, 107), (77, 5, 284, 108), (77, 6, 284, 109), (77, 7, 284, 110), (77, 8, 284, 111),
            (79, 1, 284, 114), (79, 2, 284, 115), (79, 3, 284, 116), (79, 4, 284, 117), (80, 0, 285, 32), (81, 0, 285, 33), (82, 0, 285, 34), (83, 0, 285, 35),
            (84, 0, 285, 36), (85, 1, 285, 37), (86, 1, 285, 84), (86, 2, 285, 85), (86, 3, 285, 86), (86, 4, 285, 87), (86, 5, 285, 88), (86, 6, 285, 89),
            (86, 7, 285, 90), (86, 8, 285, 91), (86, 9, 285, 92), (86, 10, 285, 93), (86, 11, 285, 94), (86, 12, 285, 95), (86, 13, 285, 96), (86, 14, 285, 97),
            (86, 15, 285, 98), (86, 16, 285, 99), (86, 17, 285, 100), (86, 18, 285, 101), (87, 0, 285, 39), (88, 0, 285, 40), (89, 0, 285, 41), (90, 0, 285, 42),
            (91, 0, 285, 43), (92, 1, 285, 44), (92, 15, 285, 45), (93, 1, 285, 46), (93, 2, 285, 47), (93, 3, 285, 102), (93, 4, 285, 103), (93, 5, 285, 104),
            (93, 6, 285, 105), (93, 7, 285, 106), (93, 8, 285, 107), (93, 9, 285, 108), (93, 10, 285, 109), (93, 11, 285, 110), (93, 12, 285, 111), (93, 13, 285, 112),
            (93, 14, 285, 113), (93, 15, 285, 114), (93, 16, 285, 115), (93, 17, 285, 116), (93, 18, 285, 117), (94, 1, 285, 48), (94, 2, 285, 49), (95, 0, 285, 50),
            (96, 1, 285, 51), (96, 2, 285, 52), (97, 0, 285, 53), (98, 0, 285, 54), (99, 1, 285, 55), (99, 2, 285, 56), (99, 3, 285, 57), (99, 4, 285, 58),
            (99, 5, 285, 59), (99, 6, 285, 60), (100, 0, 17, 24), (101, 0, 17, 25), (102, 0, 17, 26), (103, 0, 17, 27), (104, 0, 17, 28), (105, 0, 17, 29),
            (106, 0, 17, 30), (107, 0, 17, 31), (108, 0, 17, 32), (109, 0, 17, 33), (110, 0, 17, 34), (111, 0, 17, 35), (112, 0, 17, 36), (113, 0, 282, 121),
            (114, 0, 282, 122), (115, 0, 17, 39), (116, 0, 17, 40), (117, 0, 17, 41), (118, 0, 17, 42), (119, 0, 17, 43), (120, 0, 17, 44), (121, 0, 282, 123),
            (122, 0, 282, 124), (123, 0, 282, 125), (124, 0, 282, 126), (125, 0, 282, 127), (126, 0, 17, 47), (127, 0, 17, 48), (128, 0, 283, 0), (129, 1, 285, 118),
            (129, 2, 285, 119), (129, 3, 285, 120), (129, 4, 285, 121), (129, 5, 285, 122), (129, 6, 285, 123), (129, 7, 285, 124), (129, 8, 285, 125), (129, 9, 285, 126),
            (129, 10, 285, 127), (129, 11, 286, 0), (129, 12, 286, 1), (129, 13, 286, 2), (129, 14, 286, 3), (129, 15, 286, 4), (129, 16, 286, 5), (129, 17, 286, 6),
            (129, 18, 286, 7), (130, 0, 283, 1), (132, 0, 242, 62), (134, 0, 267, 116), (135, 0, 267, 117), (136, 0, 285, 63), (137, 0, 285, 64), (138, 1, 285, 65),
            (138, 2, 285, 66), (138, 3, 285, 67), (138, 4, 285, 68), (139, 0, 17, 50), (140, 1, 17, 51), (140, 15, 17, 52), (141, 0, 17, 53), (142, 0, 17, 54),
            (142, 1, 18, 112), (142, 2, 18, 113), (143, 1, 17, 55), (143, 2, 17, 56), (143, 3, 17, 57), (144, 0, 17, 58), (145, 1, 17, 59), (145, 15, 17, 60),
            (146, 0, 17, 61), (147, 1, 17, 62), (147, 15, 17, 63), (147, 16, 17, 64), (148, 0, 17, 65), (149, 0, 17, 66), (150, 0, 17, 67), (151, 1, 17, 69),
            (151, 2, 17, 70), (151, 3, 17, 71), (151, 4, 18, 47), (151, 5, 18, 51), (151, 6, 18, 52), (151, 15, 17, 68), (152, 0, 17, 72), (153, 0, 17, 73),
            (153, 1, 283, 2), (153, 2, 283, 3), (153, 3, 283, 4), (153, 4, 283, 5), (154, 0, 283, 6), (155, 1, 285, 69), (155, 2, 285, 70), (155, 3, 285, 71),
            (155, 4, 285, 72), (155, 15, 17, 78), (155, 16, 17, 77), (155, 17, 17, 76), (155, 18, 17, 75), (156, 0, 17, 83), (157, 4, 17, 87), (157, 5, 17, 88),
            (157, 6, 17, 89), (157, 7, 17, 90), (157, 8, 17, 91), (157, 9, 17, 92), (158, 1, 17, 93), (158, 2, 17, 94), (158, 3, 17, 95), (158, 4, 18, 101),
            (158, 5, 18, 102), (158, 6, 18, 103), (159, 1, 283, 7), (159, 2, 283, 8), (159, 3, 283, 9), (159, 4, 283, 10), (159, 15, 17, 98), (159, 16, 17, 99),
            (160, 0, 17, 100), (160, 1, 283, 11), (160, 2, 283, 12), (160, 3, 283, 13), (160, 4, 283, 14), (160, 5, 283, 15), (160, 6, 283, 16), (160, 7, 283, 17),
            (160, 8, 283, 18), (160, 9, 283, 19), (161, 1, 17, 101), (161, 2, 18, 98), (161, 15, 18, 99), (161, 16, 18, 100), (162, 0, 17, 102), (162, 1, 18, 107),
            (162, 2, 18, 108), (162, 3, 18, 109), (162, 4, 18, 110), (163, 1, 17, 103), (163, 15, 17, 104), (163, 16, 17, 105), (164, 0, 17, 106), (164, 1, 285, 73),
            (164, 2, 285, 74), (164, 3, 285, 75), (164, 4, 285, 76), (165, 0, 18, 106), (165, 1, 17, 107), (165, 2, 17, 108), (165, 3, 17, 109), (165, 4, 17, 110),
            (166, 0, 17, 111), (167, 15, 17, 112), (167, 16, 17, 113), (167, 17, 17, 114), (168, 0, 17, 115), (168, 15, 17, 116), (169, 1, 17, 117), (169, 2, 283, 20),
            (170, 0, 17, 118), (171, 0, 17, 119), (171, 1, 285, 77), (171, 2, 285, 78), (171, 3, 285, 79), (172, 0, 17, 120), (173, 0, 17, 121), (173, 1, 283, 21),
            (173, 2, 283, 22), (173, 3, 283, 23), (173, 4, 283, 24), (173, 5, 283, 25), (174, 0, 17, 122), (174, 1, 283, 26), (174, 2, 283, 27), (174, 15, 283, 28),
            (174, 16, 283, 29), (175, 1, 285, 80), (175, 2, 285, 81), (175, 3, 285, 82), (175, 15, 17, 124), (175, 16, 17, 125), (176, 0, 17, 126), (176, 1, 283, 30),
            (176, 2, 283, 31), (176, 3, 283, 32), (176, 4, 283, 33), (176, 5, 283, 34), (177, 1, 283, 35), (177, 2, 283, 36), (177, 3, 283, 37), (177, 4, 283, 38),
            (177, 5, 283, 39), (177, 6, 283, 40), (177, 7, 283, 41), (177, 8, 283, 42), (177, 9, 283, 43), (177, 15, 18, 1), (177, 16, 18, 2), (178, 0, 18, 3),
            (178, 1, 283, 45), (178, 2, 283, 46), (178, 3, 283, 47), (178, 4, 283, 48), (178, 5, 283, 49), (178, 15, 283, 44), (179, 0, 18, 4), (180, 0, 18, 5),
            (181, 0, 18, 6), (182, 0, 18, 7), (184, 1, 17, 84), (184, 2, 17, 85), (184, 3, 17, 86), (184, 15, 17, 96), (185, 0, 267, 112), (186, 0, 267, 113),
            (187, 0, 267, 114), (188, 0, 267, 115), (190, 1, 18, 13), (190, 2, 18, 12), (190, 14, 18, 8), (191, 0, 18, 14), (191, 1, 18, 9), (191, 14, 18, 10),
            (192, 1, 18, 18), (192, 2, 18, 45), (192, 3, 18, 46), (192, 4, 18, 49), (193, 1, 18, 21), (193, 2, 18, 22), (193, 14, 18, 114), (193, 15, 18, 20),
            (194, 1, 18, 15), (194, 2, 18, 16), (194, 3, 18, 17), (194, 4, 18, 19), (194, 5, 18, 50), (194, 14, 18, 115), (195, 14, 18, 116), (195, 15, 18, 24),
            (195, 16, 18, 25), (195, 17, 18, 23), (196, 1, 18, 26), (196, 14, 18, 117), (196, 15, 18, 27), (196, 16, 18, 28), (196, 17, 18, 29), (197, 14, 18, 118),
            (197, 15, 18, 30), (197, 16, 18, 31), (197, 17, 18, 111), (198, 14, 18, 119), (198, 15, 18, 32), (198, 16, 18, 33), (200, 1, 18, 42), (200, 2, 18, 43),
            (200, 3, 18, 44), (200, 14, 18, 120), (200, 16, 18, 34), (202, 0, 18, 35), (203, 0, 18, 36), (204, 1, 18, 37), (204, 14, 18, 121), (204, 15, 18, 38),
            (205, 1, 283, 50), (205, 2, 283, 51), (205, 3, 283, 52), (205, 4, 283, 53), (205, 5, 283, 54), (205, 15, 283, 55), (205, 16, 283, 56), (205, 17, 283, 57),
            (205, 18, 283, 72), (206, 0, 18, 41), (208, 1, 283, 58), (208, 2, 283, 59), (208, 3, 283, 60), (208, 4, 283, 61), (208, 5, 283, 62), (208, 6, 283, 63),
            (208, 7, 283, 73), (208, 8, 283, 74), (212, 1, 283, 64), (212, 2, 283, 65), (213, 0, 283, 66), (215, 0, 254, 56), (216, 0, 254, 57), (217, 0, 254, 58),
            (218, 0, 258, 125), (220, 0, 18, 53), (221, 0, 18, 54), (223, 0, 18, 55), (224, 0, 18, 56), (225, 0, 18, 57), (226, 0, 283, 67), (230, 0, 18, 59),
            (231, 0, 18, 60), (232, 0, 18, 61), (233, 0, 18, 62), (234, 0, 18, 64), (235, 0, 18, 65), (236, 0, 18, 66), (237, 0, 18, 67), (238, 0, 18, 69),
            (238, 1, 18, 84), (238, 2, 18, 85), (239, 0, 18, 70), (240, 0, 18, 71), (241, 0, 18, 72), (242, 0, 18, 73), (243, 0, 18, 75), (244, 0, 18, 76),
            (245, 0, 18, 77), (246, 0, 18, 78), (247, 0, 283, 68), (248, 0, 18, 80), (249, 0, 18, 81), (250, 0, 283, 69), (251, 0, 283, 70), (252, 0, 283, 71),
            (253, 0, 258, 126), (254, 0, 258, 127), (256, 0, 292, 108), (257, 0, 292, 109), (258, 0, 292, 110), (259, 1, 292, 111), (259, 2, 292, 112), (259, 3, 292, 113),
            (259, 4, 292, 114), (259, 5, 292, 115), (259, 6, 292, 116), (259, 7, 292, 117), (259, 8, 292, 118), (259, 9, 292, 119), (259, 10, 292, 120), (259, 11, 292, 121),
            (259, 12, 292, 122), (259, 13, 292, 123), (259, 14, 292, 124), (259, 15, 292, 125), (260, 0, 292, 126), (261, 0, 292, 127), (262, 0, 293, 0), (263, 0, 302, 66),
            (264, 1, 302, 67), (264, 2, 302, 68), (264, 3, 302, 69), (264, 4, 302, 70), (264, 5, 302, 71), (264, 6, 302, 72), (264, 7, 302, 73), (264, 8, 302, 74),
            (264, 9, 302, 75), (264, 10, 302, 76), (264, 11, 302, 77), (265, 0, 293, 1), (266, 0, 302, 78), (267, 0, 307, 19), (268, 1, 293, 2), (268, 2, 293, 3),
            (269, 1, 293, 4), (269, 2, 293, 5), (270, 1, 293, 6), (270, 2, 293, 7), (271, 1, 293, 8), (271, 2, 293, 9), (271, 3, 293, 10), (271, 4, 293, 11),
            (271, 5, 293, 12), (271, 6, 293, 13), (271, 7, 293, 14), (271, 8, 293, 15), (271, 9, 293, 16), (271, 10, 293, 17), (271, 11, 293, 18), (271, 12, 293, 19),
            (271, 13, 293, 20), (271, 14, 293, 21), (271, 15, 293, 22), (271, 16, 293, 23), (271, 17, 293, 24), (271, 18, 293, 25), (272, 1, 302, 79), (272, 2, 302, 80),
            (273, 1, 307, 20), (273, 2, 307, 21), (274, 1, 311, 108), (274, 2, 311, 109), (275, 1, 311, 110), (275, 2, 311, 111), (275, 3, 311, 112), (275, 4, 311, 113),
            (275, 5, 311, 114), (275, 6, 311, 115), (275, 7, 311, 116), (275, 8, 311, 117), (275, 9, 311, 118), (275, 10, 311, 119), (275, 11, 311, 120), (275, 12, 311, 121),
            (275, 13, 311, 122), (275, 14, 311, 123), (275, 15, 311, 124), (275, 16, 311, 125), (276, 1, 318, 101), (276, 2, 318, 102), (281, 0, 307, 22), (286, 0, 316, 59),
            (288, 0, 333, 8), (289, 0, 337, 37), (291, 1, 342, 69),
        };

        /// <summary>
        /// The maps whose image is a placeholder rather than a map: the parchment stamped "Dummy Map" over a stand-in floor
        /// (one image, shipped 30 times) and the blank "NO MAP" parchment (two images), found by their pixels; all but one place the 0x31 quad at (0, 0)
        /// (read 2026-10-31, round 2 of #168: Castle Zvahl Keep's home point opened on its "Dummy Map" map 0, image-33).
        /// A zone that also has real maps leaves these out (<see cref="MapsOf"/>); a zone with nothing else keeps them,
        /// though retail's Map window doesn't open on them and says "There is no map for this area." there (#1553).
        /// </summary>
        private static readonly HashSet<(int Zone, int Map)> Placeholders = new()
        {
            (139, 0), (144, 0), (146, 0), (147, 16), (153, 0), (155, 15), (155, 16), (155, 17), (155, 18), (156, 0), (159, 15),
            (159, 16), (160, 0), (162, 0), (163, 1), (163, 15), (163, 16), (164, 0), (165, 0), (168, 0), (168, 15), (170, 0),
            (171, 0), (175, 15), (175, 16), (176, 0), (177, 15), (177, 16), (178, 0), (179, 0), (180, 0), (181, 0), (182, 0),
            (202, 0), (203, 0), (206, 0), (242, 0),
        };

        private static readonly Dictionary<int, byte[]> MapsByZone = BuildIndex();

        private static Dictionary<int, byte[]> BuildIndex()
        {
            var lists = new Dictionary<int, List<byte>>();
            foreach (var (zone, map, _, _) in Maps)
            {
                if (!lists.TryGetValue(zone, out var list)) lists[zone] = list = new List<byte>();
                list.Add(map);
            }
            var index = new Dictionary<int, byte[]>(lists.Count);
            foreach (var (zone, list) in lists)
            {
                var real = list.FindAll(m => !Placeholders.Contains((zone, m)));
                index[zone] = (real.Count > 0 ? real : list).ToArray();
            }
            return index;
        }

        /// <summary>Whether a map's image is a "Dummy Map" or "NO MAP" placeholder.</summary>
        public static bool IsPlaceholder(int zoneId, int map) => Placeholders.Contains((zoneId, map));

        /// <summary>The map numbers a zone has, ascending, without placeholders when it has real maps; empty for a zone without maps.</summary>
        public static IReadOnlyList<byte> MapsOf(int zoneId) => MapsByZone.TryGetValue(zoneId, out var maps) ? maps : Array.Empty<byte>();

        /// <summary>The DAT path of a zone's map (<c>ROM/18/60.DAT</c> for 231, map 0), or null.</summary>
        public static string? PathOf(int zoneId, int map)
        {
            foreach (var entry in Maps)
            {
                if (entry.Zone == zoneId && entry.Map == map)
                {
                    return Path.Combine("ROM", entry.Folder.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        entry.File.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".DAT");
                }
            }
            return null;
        }

        /// <summary>Decodes a zone map's texture, or null when the zone has no such map or its DAT is missing.</summary>
        public static DecodedTexture? Load(ResourceManager resources, int zoneId, int map)
        {
            string? path = PathOf(zoneId, map);
            if (path == null || resources.LoadDatBytes(path) is not { } dat) return null;
            return Decode(dat, path);
        }

        /// <summary>
        /// A zone's map texture and where its image sits (<see cref="ZoneMapProjection"/>), or null when the zone has no
        /// such map or its DAT is missing.
        /// </summary>
        public static (DecodedTexture Texture, ZoneMapOrigin? Origin)? LoadWithOrigin(ResourceManager resources, int zoneId, int map)
        {
            string? path = PathOf(zoneId, map);
            if (path == null || resources.LoadDatBytes(path) is not { } dat || Decode(dat, path) is not { } texture) return null;
            return (texture, ZoneMapProjection.ReadOrigin(dat));
        }

        /// <summary>The map number to show for a requested one: it if the zone has it, else the zone's first map, or -1 for none.</summary>
        public static int Resolve(int zoneId, int map)
        {
            var maps = MapsOf(zoneId);
            if (maps.Count == 0) return -1;
            foreach (byte m in maps)
            {
                if (m == map) return m;
            }
            return maps[0];
        }

        /// <summary>
        /// The map to show for a zone's floor <paramref name="collisionFloor"/> (<see cref="CollisionTriangle.MapFloor"/>, #481):
        /// that map when the zone has it, else the zone's first map (most single-map zones' floors name none;
        /// <see cref="HasSquares"/> has the exceptions), or -1 for a zone without maps.
        /// </summary>
        public static int FloorOf(int zoneId, int collisionFloor) => Resolve(zoneId, collisionFloor);

        /// <summary>
        /// The map of a point on collision floor <paramref name="collisionFloor"/>: as <see cref="FloorOf(int, int)"/>, but -1 on
        /// a floor that names no map in a multi-floor zone without a map 0. Retail has no map there: Pso'Xja's home point
        /// stands on such a floor and retail writes "There is no map for this area." (round 1 of the 2026-11-03 test).
        /// </summary>
        public static int PointMap(int zoneId, int collisionFloor)
        {
            var maps = MapsOf(zoneId);
            return collisionFloor == 0 && maps.Count > 1 && maps[0] != 0 ? -1 : FloorOf(zoneId, collisionFloor);
        }

        /// <summary>
        /// The map of the floor a character stands on (#481): the map the collision floor under <paramref name="position"/>
        /// (internal space) names (<see cref="ZoneCollisionMesh.MapFloorUnder"/>), by <see cref="PointMap"/>; -1 for none.
        /// </summary>
        public static int FloorOf(int zoneId, ZoneCollisionMesh? collision, Vector3 position) =>
            PointMap(zoneId, MapsOf(zoneId).Count > 1 && collision != null ? collision.MapFloorUnder(position) : 0);

        /// <summary>
        /// Whether retail has a map for a point on collision floor <paramref name="collisionFloor"/>, for the grid square it
        /// writes (#1553; local LSB, 2026-12-22). A floor naming a map the zone has no file for has none ("(?-?)" on Northern
        /// San d'Oria's floor 1 and Ranguemont Pass's 14), though the Map window there still opens on the
        /// zone's map with the character's marker (<see cref="FloorOf(int, int)"/>). Hall of the Gods' one file, map 0, is its
        /// floor 1's: retail writes "(H-13)" there and "(?-?)" on its floor 0. No floor of the Hall of Transference has one,
        /// although its three maps place their images.
        /// </summary>
        public static bool HasSquares(int zoneId, int collisionFloor)
        {
            if (zoneId == 14) return false;
            if (zoneId == 251) return collisionFloor == 1;
            return collisionFloor == 0 ? PointMap(zoneId, 0) >= 0 : MapsOf(zoneId).Contains((byte)collisionFloor);
        }

        /// <summary>The first texture section of a map DAT.</summary>
        public static DecodedTexture? Decode(byte[] dat, string source)
        {
            foreach (var header in DatSectionWalker.ReadHeaders(dat))
            {
                if (header.TypeCode != DatSectionType.Texture || header.DataOffset + header.DataSizeBytes > dat.Length) continue;
                var texture = TextureDecoder.DecodeTexture(dat.AsSpan(header.DataOffset, header.DataSizeBytes));
                if (texture == null) continue;
                texture.Source = DecodedTexture.SourceOf(source, header.Offset);
                return texture;
            }
            return null;
        }
    }
}
