using ALHProMobile.Services;
using System.Buffers.Binary;
using System.IO.Compression;

internal static class PictureReadbackTests
{
    internal static void Run(Action<bool, string> check)
    {
        foreach (var (w,h) in new[]{(2,2), (6,130), (192,128), (386,722), (2160,2160), (5120,2880)})
        {
            int area = w*h;
            var card = new byte[area*3/2];
            var other = new byte[card.Length];
            FrameSignature.FillProbe(card,w,h,false);
            FrameSignature.FillProbe(other,w,h,true);
            var original = new FrameSignature(card,w,h,false);
            check(original.Matches(new FrameSignature(other,w,h,true), true, out _), $"Probe I420 and NV12 {w}x{h}");
            PlaneLayout.ForEncoder(card,other,area,true);
            check(original.Matches(new FrameSignature(other,w,h,true), true, out _), "Pack the actual encoder layout");
            if (w < 100) continue;
            for (int i=0; i<card.Length; i++) other[i]=(byte)(card[i] + (i%13)-6);
            var noisy = new FrameSignature(other,w,h,false);
            check(original.Matches(noisy,true,out _) && original.Matches(noisy,false,out _), "Allow compression noise");
            for (int y=0; y<h; y++) card.AsSpan(0,w).CopyTo(other.AsSpan(y*w,w));
            for (int y=0; y<h/2; y++)
            {
                card.AsSpan(area,w/2).CopyTo(other.AsSpan(area+y*w/2,w/2));
                card.AsSpan(area+area/4,w/2).CopyTo(other.AsSpan(area+area/4+y*w/2,w/2));
            }
            var bars = new FrameSignature(other,w,h,false);
            check(!original.Matches(bars,true,out _) && !original.Matches(bars,false,out _), "Reject duplicated rows with valid geometry");
            check(bars.Matches(bars,false,out _), "Do not reject real stripes");
            card.AsSpan(0,area).CopyTo(other);
            card.AsSpan(area,area/4).CopyTo(other.AsSpan(area+area/4));
            card.AsSpan(area+area/4,area/4).CopyTo(other.AsSpan(area));
            check(!original.Matches(new FrameSignature(other,w,h,false),true,out _), "Reject reversed chroma");
            other.AsSpan().Fill(128);
            check(!original.Matches(new FrameSignature(other,w,h,false),false,out _), "Reject gray replacement");
        }

        string folder = Directory.CreateTempSubdirectory("alh-strips-").FullName;
        string path = Path.Combine(folder, "sample.png");
        try
        {
            var random = new Random(65537);
            foreach (var (w,h,scale) in new[] { (63,2111,2.0), (331,515,1.85), (1,8192,1.0), (129,99,3.0) })
            {
                int width = (int)Math.Round(w*scale), height = (int)Math.Round(h*scale);
                int stride = width*4+8, tile = 96, step = 48;
                int rows = PhotoStripPng.WindowHeight(height,tile,(double)height/h);
                int top = 0, previousEnd = 0;
                var window = new byte[rows*stride];
                var full = new byte[height*stride];
                random.NextBytes(full);
                using (var strips = new PhotoStripPng(path,width,height))
                {
                    for (int pos=0; top<height; pos+=step)
                    {
                        int next = pos+tile>=h ? height : (int)Math.Round((pos+step)*((double)height/h));
                        int bottom = (int)Math.Round(Math.Min(h,pos+tile-16)*((double)height/h));
                        if (next==height) bottom = height;
                        check(full.AsSpan(top*stride,(previousEnd-top)*stride).SequenceEqual(
                            window.AsSpan(0,(previousEnd-top)*stride)), "Retain every row in the overlap");
                        full.AsSpan(previousEnd*stride,(bottom-previousEnd)*stride)
                            .CopyTo(window.AsSpan((previousEnd-top)*stride));
                        strips.WriteRows(window,stride,next,bottom,default);
                        previousEnd=bottom;
                        top=next;
                    }
                    strips.Complete(default);
                }
                CheckPng(File.ReadAllBytes(path),full,width,height,stride,check);
            }
            var saved = File.ReadAllBytes(path);
            using (var aborted = new PhotoStripPng(path,2,4))
            {
                aborted.WriteRows(new byte[16],8,2,2,default);
                try { aborted.Complete(default); check(false,"Accepted a truncated PNG"); }
                catch (InvalidDataException) { }
                try { aborted.WriteRows(new byte[16],8,4,4,new CancellationToken(true)); check(false,"Ignored cancellation"); }
                catch (OperationCanceledException) { }
            }
            check(File.ReadAllBytes(path).SequenceEqual(saved) && Directory.GetFiles(folder).Length==1,
                "Cancellation leaves a prior destination intact and removes partial output");
        }
        finally
        {
            File.Delete(path);
            Directory.Delete(folder);
        }
        Console.WriteLine("PASS pixel readback, striped/corrupt frames and lossless sliding-window PNG");
    }

    private static void CheckPng(byte[] image, byte[] full, int width, int height, int stride, Action<bool,string> check)
    {
        using var compressed = new MemoryStream();
        check(image.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}),"PNG signature");
        int p=8, chunks=0;
        while (p<image.Length)
        {
            int n = BinaryPrimitives.ReadInt32BigEndian(image.AsSpan(p));
            var type = image.AsSpan(p+4,4);
            var body = image.AsSpan(p+8,n);
            uint crc=uint.MaxValue;
            foreach (byte x in image.AsSpan(p+4,n+4))
            {
                crc ^= x;
                for (int b=0; b<8; b++) crc = (crc & 1)==0 ? crc>>1 : (crc>>1)^0xedb88320;
            }
            check(~crc == BinaryPrimitives.ReadUInt32BigEndian(image.AsSpan(p+8+n)), "PNG CRC");
            if (type.SequenceEqual("IHDR"u8))
                check(p==8 && BinaryPrimitives.ReadInt32BigEndian(body)==width &&
                      BinaryPrimitives.ReadInt32BigEndian(body[4..])==height && body[8]==8 && body[9]==2, "RGB8 header");
            else if (type.SequenceEqual("IDAT"u8)) { chunks++; compressed.Write(body); }
            else check(type.SequenceEqual("IEND"u8) && p+12==image.Length && n==0, "PNG trailer");
            p+=12+n;
        }
        check(chunks>1,"Independent IDAT boundaries");
        compressed.Position=0;
        using var decoder = new ZLibStream(compressed,CompressionMode.Decompress);
        byte[] row=new byte[width*3+1];
        for (int y=0;y<height;y++)
        {
            decoder.ReadExactly(row);
            check(row[0]==1,"PNG Sub");
            for (int i=1;i<row.Length;i++)
            {
                if (i>3) row[i]=unchecked((byte)(row[i]+row[i-3]));
                int index = y*stride+4*((i-1)/3)+2-(i-1)%3;
                if (row[i]!=full[index]) throw new InvalidDataException($"Pixel mismatch at row {y}, component {i}");
            }
        }
        check(decoder.ReadByte()==-1,"PNG contains exactly the requested rows");
    }
}
