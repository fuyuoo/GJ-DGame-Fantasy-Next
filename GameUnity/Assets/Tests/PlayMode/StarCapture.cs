using System;
using System.Collections;
using System.Globalization;
using System.IO;
using UnityEngine;

// 仅当 Library 下创建指定采集目录时录制。相机与音频监听器直接输出本次测试帧，不读取外部视频。
public sealed class StarCapture : MonoBehaviour
{
    public const string Folder = "Library/DGame.StarCapture";
    private RenderTexture m_frame;
    private Texture2D m_pixels;
    private StreamWriter m_times;
    private FileStream m_samples;
    private readonly object m_gate = new();
    private double m_start;
    private int m_number;
    private int m_channels;
    private float m_last;
    private Vector2 m_touch;
    private float m_touchTime = -100;

    public void Touch(Vector2 p)
    {
        m_touch = p;
        m_touchTime = Time.realtimeSinceStartup;
    }

    private string m_folder;
    public void Begin(RenderTexture source, string folder = Folder)
    {
        m_folder = folder;
        m_frame = new RenderTexture(source.width / 2, source.height / 2, 0);
        m_pixels = new Texture2D(m_frame.width, m_frame.height, TextureFormat.RGB24, false);
        m_start = Time.realtimeSinceStartupAsDouble;
        m_times = File.CreateText(m_folder + "/frames.csv");
        lock (m_gate) m_samples = File.Create(m_folder + "/mix.f32");
        StartCoroutine(Frames(source));
    }

    private void OnAudioFilterRead(float[] data, int channels)
    {
        lock (m_gate)
        {
            if (m_samples == null) return;
            m_channels = channels;
            var bytes = new byte[sizeof(float) * data.Length];
            Buffer.BlockCopy(data, 0, bytes, 0, bytes.Length);
            m_samples.Write(bytes, 0, bytes.Length);
        }
    }

    private IEnumerator Frames(RenderTexture source)
    {
        var end = new WaitForEndOfFrame();
        while (true)
        {
            yield return end;
            float now = Time.realtimeSinceStartup;
            // 略小于 1/30 秒：60 帧时隔一帧取一张，不会因为差几毫秒变成隔两帧。
            if (now - m_last < .030f) continue;
            m_last = now;
            var old = RenderTexture.active;
            Graphics.Blit(source, m_frame);
            RenderTexture.active = m_frame;
            m_pixels.ReadPixels(new Rect(0, 0, m_frame.width, m_frame.height), 0, 0, false);
            RenderTexture.active = old;
            // 测试指针按下坐标，录屏上标示触点，截图保持原画面。
            float age = now - m_touchTime;
            if (age < .33f)
            {
                int r = 13 + (int)(age * 30);
                for (int y = -r; y <= r; y++)
                    for (int x = -r; x <= r; x++)
                        if (x * x + y * y <= r * r && x * x + y * y > (r - 3) * (r - 3))
                            m_pixels.SetPixel((int)m_touch.x / 2 + x, (int)m_touch.y / 2 + y, Color.yellow);
            }
            string file = $"{m_number++:D6}.jpg";
            File.WriteAllBytes(m_folder + "/" + file, m_pixels.EncodeToJPG(89));
            m_times.WriteLine(file + "," + ((double)now - m_start).ToString("F5", CultureInfo.InvariantCulture));
        }
    }

    public void Finish()
    {
        StopAllCoroutines();
        m_times?.Dispose();
        lock (m_gate)
        {
            m_samples?.Dispose();
            m_samples = null;
        }
        File.WriteAllText(m_folder + "/audio.txt", AudioSettings.outputSampleRate + " " + m_channels);
        m_frame.Release();
        Destroy(m_frame);
        Destroy(m_pixels);
        Destroy(this);
    }
}
