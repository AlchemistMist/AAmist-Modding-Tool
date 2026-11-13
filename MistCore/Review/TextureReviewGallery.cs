// Author: AAmistAI
using System.Security.Cryptography;
using System.Text;
namespace MistCore.Review;
public sealed record GalleryTexture(string? Texture,string? Model,string? ModelAngle,string Revision,DateTime ModifiedUtc);
public static class TextureReviewGallery
{
 public static IReadOnlyDictionary<string,GalleryTexture> Scan(string root,IEnumerable<string> texturePaths)
 {
  var result=new Dictionary<string,GalleryTexture>(StringComparer.OrdinalIgnoreCase);
  if(!Directory.Exists(root))return result;
  var extensions=new HashSet<string>(StringComparer.OrdinalIgnoreCase){".dds",".png",".jpg",".jpeg",".tif",".tiff",".bmp"};
  var files=Directory.EnumerateFiles(root,"*",new EnumerationOptions{RecurseSubdirectories=true,IgnoreInaccessible=true,AttributesToSkip=FileAttributes.ReparsePoint}).Where(f=>extensions.Contains(Path.GetExtension(f))).ToLookup(f=>Key(Path.GetRelativePath(root,f)),StringComparer.OrdinalIgnoreCase);
  foreach(var path in texturePaths.Distinct(StringComparer.OrdinalIgnoreCase))
  {
   var key=Key(path);
   string? Find(string suffix)=>files[key+suffix].OrderByDescending(File.GetLastWriteTimeUtc).ThenBy(f=>f,StringComparer.OrdinalIgnoreCase).FirstOrDefault();
   var texture=Find("");var model=Find("_model");var angle=Find("_model_angle");var present=new[]{texture,model,angle}.OfType<string>().ToArray();if(present.Length==0)continue;
   var candidate=new GalleryTexture(texture,model,angle,"",present.Max(File.GetLastWriteTimeUtc));
   result[path.Replace('\\','/')]=candidate with{Revision=Revision(candidate)};
  }
  return result;
 }
 public static string Revision(GalleryTexture candidate)
 {
  var signature=string.Join("|",new[]{candidate.Texture,candidate.Model,candidate.ModelAngle}.OfType<string>().Select(f=>f+":"+File.GetLastWriteTimeUtc(f).Ticks+":"+new FileInfo(f).Length));
  return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signature)));
 }
 private static string Key(string path)=>Path.ChangeExtension(path.Replace('\\','/'),null)!;
}
