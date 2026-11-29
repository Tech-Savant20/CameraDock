using System.Windows.Media.Imaging;

namespace CameraDock;

internal static class LaptopTrial
{
    public static async Task<object> Exercise(CameraService camera, string id)
    {
        await camera.StartPreviewAsync(id);
        SoftwareCrop? original = null;
        try
        {
            original = (await camera.ReadAsync(id)).SoftwareCrop
                ?? throw new NotSupportedException("The original camera did not load the CameraDock processing extension.");
            var frames = new List<object>();
            foreach (float zoom in new[] { 1f, 2f, 4f, 1f })
            {
                await camera.SetSoftwareCropForTrialAsync(id, new SoftwareCrop(zoom));
                // Let any samples already queued at the previous zoom leave the pipeline.
                await Task.Delay(500);
                var frame = new TaskCompletionSource<BitmapSource>(TaskCreationOptions.RunContinuationsAsynchronously);
                void Received(BitmapSource image) => frame.TrySetResult(image);
                camera.FrameReady += Received;
                BitmapSource image;
                try { image = await frame.Task.WaitAsync(TimeSpan.FromSeconds(10)); }
                finally { camera.FrameReady -= Received; }
                var state = (await camera.ReadAsync(id)).SoftwareCrop;
                if (state?.Zoom != zoom) throw new InvalidOperationException("The physical-camera zoom control did not read back the requested value.");
                frames.Add(new { RequestedZoom = zoom, ReadBackZoom = state.Zoom, image.PixelWidth, image.PixelHeight });
            }
            return new
            {
                Status = "Physical camera opened; 1x/2x/4x/reset controls read back and delivered live frames.",
                Frames = frames,
                Caveat = "This confirms control and frame delivery. Visual field of view and receiving-app compatibility still require independent verification. No camera images were saved."
            };
        }
        finally
        {
            try { if (original != null) await camera.SetSoftwareCropForTrialAsync(id, original); }
            finally { await camera.StopPreviewAsync(); }
        }
    }
}
