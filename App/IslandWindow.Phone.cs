using System.IO;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MyDyIsland.Core;
using QRCoder;

namespace MyDyIsland;

/// <summary>Raftaki dosyaları QR kodla telefona gönderme. Bağlantı yalnızca kod ekrandayken açıktır.</summary>
public partial class IslandWindow
{
    private readonly DispatcherTimer _phoneTimeout = new() { Interval = TimeSpan.FromMinutes(10) };
    private PhoneLink? _phone;

    private void OnSendToPhoneClick(object sender, RoutedEventArgs e) => SendToPhone([.. _settings.Shelf], ShelfStatus);

    /// <param name="status">Gönderilemezse nedeninin yazılacağı yer.</param>
    private async void SendToPhone(string[] files, System.Windows.Controls.TextBlock status)
    {
        var from = _view;
        // Kopuk bir ağ klasörü bekletebilir; arayüz donmasın.
        var (paths, address) = await Task.Run(() => (files.Where(p => File.Exists(p) || Directory.Exists(p)).ToArray(), PhoneLink.FindAddress()));
        if (_view != from) return;
        if (paths.Length == 0 || address is null)
        {
            Refuse(paths.Length == 0 ? T("Dosya artık yerinde değil.", "The file is no longer there.") : T("Bilgisayar bir Wi-Fi ya da kablolu ağa bağlı değil.", "This computer is not on a Wi-Fi or wired network."));
            return;
        }

        try
        {
            _phone = new PhoneLink(paths, address);
        }
        catch (SocketException)
        {
            Refuse(T("Bağlantı açılamadı. Güvenlik duvarı engelliyor olabilir.", "The connection could not be opened. A firewall may be blocking it."));
            return;
        }

        _phone.Sent += name => Dispatcher.BeginInvoke(() =>
        {
            if (_view != View.Phone) return;
            PhoneDetail.Text = AudioDeviceName.Shorten(name, 40) + T(" gönderildi.", " sent.");
            _phoneTimeout.Stop();
            _phoneTimeout.Start();
            Resize();
        });
        PhoneCode.Source = DrawCode(_phone.Url);
        PhoneDetail.Text = Files(paths.Length) + T(" hazır. Telefon aynı Wi-Fi'de olmalı. Windows sorarsa izin ver.", " ready. The phone must be on the same Wi-Fi. Allow access if Windows asks.");
        _phoneTimeout.Start();
        Open(View.Phone);

        void Refuse(string reason)
        {
            status.Text = reason;
            Resize();
            Shake();
        }
    }

    private static BitmapSource DrawCode(string text)
    {
        const int scale = 8;
        using var data = new QRCodeGenerator().CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var modules = data.ModuleMatrix;
        var size = modules.Count * scale;
        var pixels = new byte[size * size];
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
            pixels[y * size + x] = modules[y / scale][x / scale] ? (byte)0 : (byte)255;
        var image = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, pixels, size);
        image.Freeze();
        return image;
    }

    private void OnPhoneDoneClick(object sender, RoutedEventArgs e) => EndPhone();

    private void EndPhone()
    {
        if (_view == View.Phone) Collapse(returnFocus: true);
        else
        {
            if (_afterAlert == View.Phone) _afterAlert = null;
            ClosePhoneLink();
        }
    }

    private void ClosePhoneLink()
    {
        _phoneTimeout.Stop();
        _phone?.Dispose();
        _phone = null;
        PhoneCode.Source = null;
    }
}
