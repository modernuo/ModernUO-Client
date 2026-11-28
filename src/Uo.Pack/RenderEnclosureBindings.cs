namespace Uo.Pack;

public static class RenderEnclosureBindings
{
    public static void Validate(RenderProfiles profiles, RenderGroupCatalog groups)
    {
        if(!profiles.HasEnclosures) return;
        foreach (var profile in profiles.Entries)
        {
            if (profile.Enclosure is not { } enclosure) continue;
            var template=groups.Find(enclosure.Template);
            if(template==null) throw new InvalidDataException("render enclosure: missing template");
            bool front=false,rear=false;
            foreach(var member in template.Members)
            {
                if(member.Role!=RenderGroupRole.Enclosure) continue;
                front|=member.Socket==enclosure.FrontSocket;
                rear|=member.Socket==enclosure.RearSocket;
            }
            if(!front || !rear) throw new InvalidDataException("render enclosure: missing front/rear binding");
        }
    }
}
