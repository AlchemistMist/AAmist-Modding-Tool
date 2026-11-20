// Author: AAmistAI
using MistApp.Equipment;
namespace MistTests;
public sealed class AssetOwnershipTests
{
    [Theory]
    [InlineData("nu_m_ar_common_cloth07.chr","m_ar_common_cloth07_df.dds",true,true)]
    [InlineData("nu_m_ar_outside.chr","m_ar_common_cloth07_df.dds",false,true)]
    [InlineData("nu_m_ar_common_cloth07.chr","m_ar_outside_df.dds",true,false)]
    [InlineData("wa_m_ar_common_cloth07.chr","wa_m_ar_common_cloth07_df.dds",false,false)]
    [InlineData("nu_f_ar_common_cloth07.chr","f_ar_common_cloth07_df.dds",false,false)]
    [InlineData("nu_m_ar_common_cloth07.chr","nu_m_ar_common_cloth070_df.dds",true,false)]
    [InlineData("nu_m_ar_common_cloth07.chr","nu_m_ar_common_cloth07_df.dds",true,true)]
    [InlineData("nu_m_ar_common_cloth07.chr","ar_common_cloth07_df.dds",true,true)]
    [InlineData("nu_m_ar_common_cloth07.chr","nu_ar_common_cloth07_df.dds",true,true)]
    [InlineData("nu_m_ar_common_cloth07.chr","wa_ar_common_cloth07_df.dds",true,false)]
    public void UsesEntryFamilySlotAndReferenceContext(string chr,string diffuse,bool ownsChr,bool ownsDiffuse)
    {
        var details=new AssetHoverDetails(chr,diffuse){ChrKey="shared/"+chr,DiffuseKey="outside/"+diffuse};
        Assert.Equal(new AssetOwnershipDetails(ownsChr,ownsDiffuse),AssetOwnership.Read("nu_m_ar_old_name.cdf","common_cloth07","ar",details));
    }
    [Theory]
    [InlineData("fe_m_bo_cosplay_sneakers01.cdf","fe_bo_cosplay_sneakers01_df.dds",true)]
    [InlineData("fe_f_bo_cosplay_sneakers01.cdf","fe_bo_cosplay_sneakers01_df.dds",true)]
    [InlineData("fe_f_bo_cosplay_sneakers01.cdf","bo_cosplay_sneakers01_df.dds",true)]
    [InlineData("fe_f_bo_cosplay_sneakers01.cdf","m_bo_cosplay_sneakers01_df.dds",false)]
    [InlineData("nu_f_bo_cosplay_sneakers01.cdf","fe_bo_cosplay_sneakers01_df.dds",false)]
    [InlineData("fe_f_bo_cosplay_sneakers01.cdf","fe_bo_cosplay_sneakers02_df.dds",false)]
    public void PrefixFreeAndRaceOnlyBootTexturesCanBelongToBothGenders(string cdf,string diffuse,bool expected)
    {
        Assert.Equal(expected,AssetOwnership.Read(cdf,"cosplay_sneakers01","bo",new("",""){DiffuseKey=diffuse}).DiffuseOwner);
    }
    [Fact]
    public void EachRaceCanOwnAnIndependentDiffuseOrConsumeAnotherFamily()
    {
        var own=new AssetHoverDetails("",""){DiffuseKey="wa_m_ar_common_cloth07_df.dds|m_ar_skin_df.dds"};
        Assert.True(AssetOwnership.Read("wa_m_ar_old.cdf","common_cloth07","ar",own).DiffuseOwner);
        Assert.False(AssetOwnership.Read("nu_m_ar_old.cdf","common_cloth07","ar",own).DiffuseOwner);
        Assert.False(AssetOwnership.Read("wa_m_ar_old.cdf","other_family","ar",own).DiffuseOwner);
        Assert.Equal(new AssetOwnershipDetails(false,false),AssetOwnership.Read("wa_m_ar_old.cdf","common_cloth07","ar",new("Unavailable","Unavailable")));
    }
}
