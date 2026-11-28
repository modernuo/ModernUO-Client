using ClassicUO.Game.GameObjects;

namespace ClassicUO.Game.Scenes;

internal partial class GameScene
{
    private bool IsRenderFoliage(GameObject obj, bool canonical)
        => canonical || RenderFoliageGroups.IsMember(_world.Map?.RenderGroups,obj);

    private bool ApplyRenderFoliageGroup(GameObject seed)
    {
        var visitor = new FoliageGroupStamp { Scene = this };
        return RenderFoliageGroups.Visit(_world.Map.RenderGroups,seed,ref visitor);
    }

    private struct FoliageGroupStamp : IRenderFoliageVisitor
    {
        internal GameScene Scene;
        public void Visit(object member)
        {
            if (member is not GameObject obj) return;
            if (_gpuItemCheckSame && Scene._gpuItemPass == 1) Scene.GpuProbeFoliageStamp(obj);
            obj.FoliageIndex = Scene.FoliageIndex;
        }
    }
}
