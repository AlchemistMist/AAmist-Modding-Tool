// Author: AAmistAI
using MistApp.Equipment;
using MistCore.Blender;
namespace MistTests;
public sealed class EquipmentPreviewScratchTests
{
    [Fact]
    public void ImageMovesToMemoryAndScratchFilesAreDeletedOnDispose()
    {
        string directory;string image;
        using(var scratch=new BlenderScratch())
        {
            directory=scratch.DirectoryPath;Directory.CreateDirectory(Path.Combine(directory,"images"));
            File.WriteAllBytes(Path.Combine(directory,"images/test.png"),[1,2,3]);
            image=BlenderScratch.ReadImage(directory,"images/test.png");
            Assert.Equal("data:image/png;base64,AQID",image);
            Assert.Throws<InvalidDataException>(()=>BlenderScratch.ReadImage(directory,"../outside.png"));
        }
        Assert.False(Directory.Exists(directory));Assert.Equal("data:image/png;base64,AQID",image);
    }
}
