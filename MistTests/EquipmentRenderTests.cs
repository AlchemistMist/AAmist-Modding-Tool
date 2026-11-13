// Author: AAmistAI
using System.Text.Json;
using MistApp.Equipment;
using MistCore.Blender;
namespace MistTests;
public sealed class EquipmentRenderTests
{
    private const string Catalogue="""{"families":[{"entries":[{"cells":{"nu_m":{"parts":[{"part":"ar","cdf":"objects/nu_m_ar_blue.cdf"},{"part":"gv","cdf":"objects/nu_m_gv_red.cdf"}]},"nu_f":{"parts":[{"part":"gv","cdf":"objects/nu_f_gv_red.cdf"}]}}}]}]}""";
    [Fact]
    public void ProgressParsesStructuredRecordsAndIgnoresBlenderConsoleNoise()
    {
        var p=BlenderProgress.Parse("MIST_PROGRESS {\"processed\":7,\"total\":20,\"rendered\":3,\"reused\":3,\"failed\":1}");
        Assert.Equal(new BlenderProgress(7,20,3,3,1),p);
        Assert.Null(BlenderProgress.Parse("Blender 4.3.2"));Assert.Null(BlenderProgress.Parse("MIST_PROGRESS {}"));
    }
    [Fact]
    public void PreviewCanMixFamiliesButNotRaceGenderOrDuplicateSlots()
    {
        using var doc=JsonDocument.Parse(Catalogue);
        var chest=new PreviewPart("ar","objects/nu_m_ar_blue.cdf");var gloves=new PreviewPart("gv","objects/nu_m_gv_red.cdf");
        var plan=SetPreviewPlan.Create(doc.RootElement,"nu_m",[chest,gloves],false);
        using var serialized=JsonDocument.Parse(JsonSerializer.Serialize(plan));
        var cell=serialized.RootElement.GetProperty("families")[0].GetProperty("entries")[0].GetProperty("cells").GetProperty("nu_m");
        Assert.Equal(2,cell.GetProperty("parts").GetArrayLength());Assert.Equal("set",cell.GetProperty("jobKey").GetString());
        Assert.Throws<ArgumentException>(()=>SetPreviewPlan.Create(doc.RootElement,"nu_f",[chest],true));
        Assert.Throws<ArgumentException>(()=>SetPreviewPlan.Create(doc.RootElement,"nu_m",[chest,chest],false));
        Assert.Throws<ArgumentException>(()=>SetPreviewPlan.Create(doc.RootElement,"nu_m",[chest,gloves],true));
        Assert.Throws<ArgumentException>(()=>SetPreviewPlan.Create(doc.RootElement,"nu_m",[],false));
    }
}
