using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Spira;

internal record ChatAttachment(string Name,byte[] Bytes,BitmapSource? Preview=null,bool Compressed=false,string? Report=null) {
    const int MaxPixels=80_000_000;
    static readonly HashSet<string> Images=new(StringComparer.OrdinalIgnoreCase){".jpg",".jpeg",".png",".bmp",".tif",".tiff",".gif",".webp"};
    public static bool ImageName(string file)=>Images.Contains(Path.GetExtension(file));
    static BitmapSource Decode(Stream stream,int maxWidth) {
        var info=BitmapDecoder.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None).Frames[0];
        if((long)info.PixelWidth*info.PixelHeight>MaxPixels)throw new InvalidDataException("Слишком большое разрешение. Уменьшите снимок.");
        int w=info.PixelWidth,h=info.PixelHeight;
        stream.Position=0;
        var bitmap=new BitmapImage();
        bitmap.BeginInit();
        bitmap.CacheOption=BitmapCacheOption.OnLoad;
        bitmap.StreamSource=stream;
        if(Math.Max(w,h)>maxWidth){
            if(w>h)bitmap.DecodePixelWidth=maxWidth;else bitmap.DecodePixelHeight=maxWidth;
        }
        bitmap.EndInit();bitmap.Freeze();
        return bitmap;
    }
    public static BitmapSource? Thumb(byte[] data,int max=400) {
        try{using var ms=new MemoryStream(data,false);return Decode(ms,max);}
        catch(Exception ex)when(ex is not OutOfMemoryException){return null;}
    }
    public static ChatAttachment Load(string path) {
        string name=Path.GetFileName(path);
        if(name.Length>220)throw new InvalidDataException("Сократите имя файла до 220 знаков.");
        using var source=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(source.Length<=ChatFrame.Limit) {
            var bytes=new byte[source.Length];source.ReadExactly(bytes);
            return new(name,bytes,ImageName(name)?Thumb(bytes):null);
        }
        if(!ImageName(name)||source.Length>160L*1024*1024)throw new InvalidDataException("Лимит файла — 10 МБ. Для сжатия выберите изображение до 160 МБ.");
        var decoder=BitmapDecoder.Create(source,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
        if(decoder.Frames.Count!=1)throw new InvalidDataException("Нельзя уменьшить многостраничный файл или анимацию без потери кадров.");
        source.Position=0;
        return Encode(Decode(source,5200),name,true);
    }
    public static ChatAttachment Encode(BitmapSource original,string name,bool compress=false) {
        if((long)original.PixelWidth*original.PixelHeight>MaxPixels)throw new InvalidDataException("Уменьшите разрешение изображения.");
        static byte[] Pack(BitmapSource bitmap,BitmapEncoder encoder) {
            using var ms=new MemoryStream();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));encoder.Save(ms);return ms.ToArray();
        }
        if(!compress) {
            var png=Pack(original,new PngBitmapEncoder());
            if(png.Length<=ChatFrame.Limit)return new(Path.ChangeExtension(name,"png"),png,Thumb(png));
        }
        var image=original;
        foreach(int quality in new[]{93,85,78,75,72}) {
            if(quality<85) {
                image=new TransformedBitmap(image,new ScaleTransform(.76,.76));
                image.Freeze();
            }
            var jpeg=Pack(image,new JpegBitmapEncoder{QualityLevel=quality});
            if(jpeg.Length<=ChatFrame.Limit)return new(Path.ChangeExtension(name,"jpg"),jpeg,Thumb(jpeg),true);
        }
        throw new InvalidDataException("Не удалось уменьшить изображение до 10 МБ.");
    }
}
