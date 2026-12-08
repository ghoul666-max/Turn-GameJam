using System;
using System.Collections.Generic;
using Turn.Core;

namespace Turn.View
{
    /// <summary>原图拼接布局；Art 0 横边、1 竖边、2 转角、3 第二张横边。裁短末片而不拉伸。</summary>
    public readonly struct MapBorderStripPiece
    {
        public readonly Vec2 Center;
        public readonly float Width, Height, CropX, CropY;
        public readonly int Art;
        public readonly bool FlipX, FlipY;
        public MapBorderStripPiece(Vec2 center, float width, float height, int art,
            bool flipX, bool flipY, float cropX = 1f, float cropY = 1f)
        { Center = center; Width = width; Height = height; Art = art; FlipX = flipX; FlipY = flipY; CropX = cropX; CropY = cropY; }
    }

    public enum MapBorderSide { Top, Right, Bottom, Left }

    /// <summary>纯数学生成的只读布局项：脚底在活动矩形外，不注册障碍或修改边界。</summary>
    public readonly struct MapBorderPiece
    {
        public readonly Vec2 Foot;
        public readonly float Width, Height, Coverage;
        public readonly int Layer, Art;
        public readonly MapBorderSide Side;
        public readonly bool Flip;
        public readonly bool Corner;
        public MapBorderPiece(Vec2 foot, float width, float height, float coverage, int layer, int art, MapBorderSide side, bool flip, bool corner = false)
        { Foot = foot; Width = width; Height = height; Coverage = coverage; Layer = layer; Art = art; Side = side; Flip = flip; Corner = corner; }
    }

    /// <summary>只处理布局数学，方便 dotnet 功能测试；不访问 Unity，也不消耗 ITurnContext.Random。</summary>
    public static class MapBorderLayout
    {
        /// <summary>两套原图同为右上角 L 形；透明开口取原图最大完整空矩形，不让转角盖进活动区域。</summary>
        public static List<MapBorderStripPiece> BuildStrips(BoundsRect bounds, PlaneId plane, float padding, MapBorderConfig settings)
        {
            var pieces = new List<MapBorderStripPiece>();
            if (!Finite(padding) || padding <= 0f || (plane != PlaneId.Volcano && plane != PlaneId.Ocean) ||
                !Finite(bounds.Min.X) || !Finite(bounds.Min.Y) || !Finite(bounds.Max.X) || !Finite(bounds.Max.Y) ||
                !Finite(bounds.Size.X) || !Finite(bounds.Size.Y) || bounds.Size.X <= 0f || bounds.Size.Y <= 0f) return pieces;
            var config = MapBorderConfig.Snapshot(settings);
            if (!config.Enabled || !config.UseStripArt) return pieces;
            bool mushroom = plane == PlaneId.Volcano;
            float openingX = mushroom ? 1376f : 1390f, openingY = 1479f;
            float verticalWidth = mushroom ? 654f : 658f, horizontalHeight = mushroom ? 570f : 569f;
            float gap = config.BoundaryGap;
            float left = bounds.Min.X - gap, right = bounds.Max.X + gap;
            float bottom = bounds.Min.Y - gap, top = bounds.Max.Y + gap;
            // 按较窄的一边保证完整覆盖镜头。整套横、竖、角使用同一像素比例，不对图片单轴拉伸。
            float scale = MathF.Max(config.StripDepth, padding) / MathF.Min(verticalWidth, horizontalHeight);
            // 小地图允许角片在活动区域外重叠；禁止为避免重叠而缩小后再次露出外沿。
            // 极小外沿或异常巨大地图沿用有数量保护的旧布局，避免生成数百万张纸片。
            if (!Finite(scale) || scale < .0001f ||
                (right - left) / (2048f * scale) > 512f || (top - bottom) / (2048f * scale) > 512f) return pieces;
            for (int sy = -1; sy <= 1; sy += 2)
                for (int sx = -1; sx <= 1; sx += 2)
                    pieces.Add(new MapBorderStripPiece(new Vec2((sx < 0 ? left : right) + sx * (1024f - openingX) * scale,
                        (sy < 0 ? bottom : top) + sy * (1024f - openingY) * scale), 2048f * scale, 2048f * scale, 2, sx < 0, sy < 0));
            float startX = left + openingX * scale, endX = right - openingX * scale;
            float startY = bottom + openingY * scale, endY = top - openingY * scale;
            float length = 2048f * scale;
            for (int side = 0; side < 2; side++)
            {
                bool flip = side == 0;
                for (float x = startX; x < endX - .0001f; x += length)
                {
                    float width = MathF.Min(length, endX - x);
                    int tile = (int)MathF.Round((x - startX) / length);
                    pieces.Add(new MapBorderStripPiece(new Vec2(x + width * .5f,
                        (flip ? bottom : top) + (flip ? -1f : 1f) * horizontalHeight * scale * .5f),
                        width, horizontalHeight * scale, !mushroom && tile % 2 == 1 ? 3 : 0, false, flip, width / length));
                }
                for (float y = startY; y < endY - .0001f; y += length)
                {
                    float height = MathF.Min(length, endY - y);
                    pieces.Add(new MapBorderStripPiece(new Vec2((flip ? left : right) + (flip ? -1f : 1f) * verticalWidth * scale * .5f,
                        y + height * .5f), verticalWidth * scale, height, 1, flip, false, 1f, height / length));
                }
            }
            return pieces;
        }

        public static List<MapBorderPiece> Build(BoundsRect bounds, PlaneId plane, float padding,
            MapBorderConfig settings, float[] artAspectRatios, float groundProjection = .83f)
        {
            var result = new List<MapBorderPiece>();
            if (!Finite(padding) || padding <= 0f ||
                !Finite(bounds.Min.X) || !Finite(bounds.Min.Y) || !Finite(bounds.Max.X) || !Finite(bounds.Max.Y) ||
                !Finite(bounds.Max.X - bounds.Min.X) || !Finite(bounds.Max.Y - bounds.Min.Y) ||
                bounds.Max.X <= bounds.Min.X || bounds.Max.Y <= bounds.Min.Y ||
                (plane != PlaneId.Volcano && plane != PlaneId.Ocean)) return result;
            int expected = plane == PlaneId.Volcano ? 3 : 2;
            if (artAspectRatios == null || artAspectRatios.Length != expected) return result;
            for (int i = 0; i < expected; i++)
                if (!Finite(artAspectRatios[i]) || artAspectRatios[i] < .05f || artAspectRatios[i] > 20f) return result;
            var config = MapBorderConfig.Snapshot(settings);
            if (!config.Enabled) return result;
            var random = new Random(unchecked(config.Seed ^ ((int)plane + 1) * 7919));
            for (int layer = 0; layer < 3; layer++)
                for (int side = 0; side < 4; side++)
                    BuildSide(result, bounds, plane, padding, config, artAspectRatios, random, layer, (MapBorderSide)side, MathF.Max(.2f, MathF.Min(1f, groundProjection)));
            for (int layer = 0; layer < 3; layer++)
                BuildCorners(result, bounds, config, artAspectRatios, random, layer);
            return result;
        }

        private static void BuildSide(List<MapBorderPiece> output, BoundsRect bounds, PlaneId plane, float padding,
            MapBorderConfig config, float[] aspects, Random random, int layerIndex, MapBorderSide side, float groundProjection)
        {
            var layer = config.Layer(layerIndex);
            bool horizontal = side == MapBorderSide.Top || side == MapBorderSide.Bottom;
            int firstArt = layerIndex == 2 && horizontal ? aspects.Length - 1 : 0;
            int choices = (layerIndex < 2 || !horizontal) && plane == PlaneId.Volcano ? 2 : 1;
            float minAspect = aspects[firstArt], maxAspect = minAspect;
            for (int i = 1; i < choices; i++)
            { minAspect = MathF.Min(minAspect, aspects[firstArt + i]); maxAspect = MathF.Max(maxAspect, aspects[firstArt + i]); }
            float height = config.HeightScale * layer.Height;
            if (side == MapBorderSide.Bottom) height *= config.BottomHeightScale;
            if (!horizontal) height *= config.SideHeightScale;
            // A conservative axis span ensures narrow sprites cannot open gaps after size jitter.
            float minHeight = MathF.Min(height * (1f - config.SizeVariation), config.MaximumPieceWidth / maxAspect);
            float minCoverage = minHeight * (horizontal ? minAspect : 1f / groundProjection);
            float depthVariation = layerIndex == 2 ? config.NearDepthVariation : config.DepthVariation;
            float reserve = MathF.Min(config.CornerReserve, MathF.Min(bounds.Size.X, bounds.Size.Y) * .2f);
            float min = (horizontal ? bounds.Min.X : bounds.Min.Y) + reserve;
            float max = (horizontal ? bounds.Max.X : bounds.Max.Y) - reserve;
            float length = max - min;
            double wanted = Math.Ceiling(length / MathF.Max(.01f, minCoverage * (1f - config.Overlap)));
            int count = (int)Math.Min(config.MaxPiecesPerSide - 1, Math.Max(2d, wanted));
            float step = length / count;
            // Reaching the count cap leaves the dark backing visible; it must never turn one piece into a giant wall.
            for (int i = 0; i <= count; i++)
            {
                int art = firstArt + (choices > 1 ? random.Next(choices) : 0);
                float variation = 1f + ((float)random.NextDouble() * 2f - 1f) * config.SizeVariation;
                float pieceHeight = MathF.Min(height * variation, config.MaximumPieceWidth / aspects[art]);
                float width = pieceHeight * aspects[art];
                float coverage = horizontal ? width : pieceHeight / groundProjection;
                // Different phase for each layer, with extra pieces beyond both ends to seal corners.
                float along = MathF.Max(min, MathF.Min(max, min + step * (i + (layerIndex - 1) / 3f)));
                float outside = config.BoundaryGap + layer.Distance + (float)random.NextDouble() * depthVariation;
                Vec2 foot;
                if (side == MapBorderSide.Top) foot = new Vec2(along, bounds.Max.Y + outside);
                else if (side == MapBorderSide.Bottom) foot = new Vec2(along, bounds.Min.Y - outside);
                else if (side == MapBorderSide.Right) foot = new Vec2(bounds.Max.X + width * .5f + outside, along);
                else foot = new Vec2(bounds.Min.X - width * .5f - outside, along);
                output.Add(new MapBorderPiece(foot, width, pieceHeight, coverage, layerIndex, art, side, (side == MapBorderSide.Left || (horizontal && random.Next(2) == 0))));
            }
        }

        private static void BuildCorners(List<MapBorderPiece> output, BoundsRect bounds, MapBorderConfig config, float[] aspects, Random random, int layer)
        {
            float reserve = MathF.Min(config.CornerReserve, MathF.Min(bounds.Size.X, bounds.Size.Y) * .2f);
            for (int corner = 0; corner < 4; corner++)
            {
                int sx = corner % 2 == 0 ? -1 : 1, sy = corner < 2 ? 1 : -1;
                float x = sx < 0 ? bounds.Min.X : bounds.Max.X, y = sy > 0 ? bounds.Max.Y : bounds.Min.Y;
                // An exclusive five-piece cluster replaces the two extending straight rows.
                for (int i = 0; i < 5; i++)
                {
                    int art = aspects.Length == 3 ? i % 2 : 0;
                    float h = config.Layer(layer).Height * config.HeightScale * config.SideHeightScale;
                    if (sy < 0) h *= config.BottomHeightScale;
                    h *= .85f + (float)random.NextDouble() * .15f;
                    h = MathF.Min(h, config.MaximumPieceWidth / aspects[art]);
                    float w = h * aspects[art], distance = config.BoundaryGap + config.Layer(layer).Distance;
                    Vec2 foot = i < 3
                        ? new Vec2(x - sx * reserve * (1f - i / 2f), y + sy * distance)
                        : new Vec2(x + sx * (w * .5f + distance), y - sy * reserve * ((i - 2) / 2f));
                    output.Add(new MapBorderPiece(foot, w, h, w, layer, art,
                        i < 3 ? (sy > 0 ? MapBorderSide.Top : MapBorderSide.Bottom) : (sx > 0 ? MapBorderSide.Right : MapBorderSide.Left), sx < 0, true));
                }
            }
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
