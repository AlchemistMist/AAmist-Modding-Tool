// Author: AAmistAI
using MistModules.Npcs.Services;
namespace MistTests;
public sealed class NpcOutfitRelatedTests
{
    private static OutfitPackSummary Pack(long id,string name,long chest,long head=0)=>new(id,name,[],new(){{"shirt_id",chest},{"headgear_id",head}});
    [Fact]
    public void MatchesSameItemInEnabledSlotWithoutMatchingEmptySlotsOrSelf()
    {
        var source=Pack(1,"Source",100);var sameChest=Pack(2,"Chest",100);var other=Pack(3,"Other",200);var empty=Pack(4,"Empty",0);
        var matches=NpcOutfitService.RelatedPacks([source,sameChest,other,empty],source.Id,source.Items!,new HashSet<string>{"shirt_id","headgear_id"});
        var match=Assert.Single(matches);Assert.Equal(2,match.Pack.Id);Assert.Equal(new[]{"shirt_id"},match.MatchingSlots);
    }
    [Fact]
    public void SlotButtonsUseAnyEnabledSlotAndNoSlotsShowsNothing()
    {
        var source=Pack(1,"Source",100,300);var packs=new[]{source,Pack(2,"Chest",100),Pack(3,"Head",200,300),Pack(4,"Both",100,300)};
        Assert.Equal(3,NpcOutfitService.RelatedPacks(packs,1,source.Items!,new HashSet<string>{"shirt_id","headgear_id"}).Count);
        var chest=NpcOutfitService.RelatedPacks(packs,1,source.Items!,new HashSet<string>{"shirt_id"});Assert.Equal(new long[]{4,2},chest.Select(p=>p.Pack.Id));
        Assert.Empty(NpcOutfitService.RelatedPacks(packs,1,source.Items!,new HashSet<string>()));
    }
    [Fact]
    public void ComparesDraftItemsWithoutChangingSavedPackMetadata()
    {
        var source=Pack(1,"Source",100);var candidates=new[]{source,Pack(2,"Saved match",100),Pack(3,"Draft match",200)};
        var draft=new Dictionary<string,long>(source.Items!){{"shirt_grade_id",0}};draft["shirt_id"]=200;
        var match=Assert.Single(NpcOutfitService.RelatedPacks(candidates,1,draft,new HashSet<string>{"shirt_id"}));
        Assert.Equal(3,match.Pack.Id);Assert.Equal(100,source.Items!["shirt_id"]);Assert.Equal(200,draft["shirt_id"]);
    }
    [Fact]
    public void SameNumberInAnotherSlotDoesNotMatch()
    {
        var source=Pack(1,"Source",100);var wrongSlot=Pack(2,"Wrong slot",200,100);
        Assert.Empty(NpcOutfitService.RelatedPacks([wrongSlot],1,source.Items!,new HashSet<string>{"shirt_id"}));
    }
    [Fact]
    public void PreviewContextUsesRequestedGenderAndPreferredRaceWithoutChangingSourceUsers()
    {
        var sourceMale=new OutfitNpc(1,"Source",1,10,"nuian_male","nu_m.cdf",0);
        var sourceFemale=new OutfitNpc(2,"Source",1,11,"nuian_female","nu_f.cdf",0);
        var elf=new OutfitNpc(3,"Elf",3,16,"elf_male","el_m.cdf",0);
        var related=Pack(9,"Related",100) with{Users=[elf]};var users=new[]{sourceMale,sourceFemale};
        Assert.Same(sourceMale,NpcOutfitService.RelatedPreviewNpc(related,users,"nu","m"));
        Assert.Same(sourceFemale,NpcOutfitService.RelatedPreviewNpc(related,users,"nu","f"));
        Assert.Same(elf,NpcOutfitService.RelatedPreviewNpc(related,users,"el","m"));
        Assert.Null(NpcOutfitService.RelatedPreviewNpc(related,[],"nu","f"));Assert.Equal(2,users.Length);Assert.Single(related.Users);
    }
}
