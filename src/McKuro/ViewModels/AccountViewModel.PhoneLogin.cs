using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using McKuro.Companion;
using McKuro.Core.Models.Kuro;
using McKuro.Services;
using QRCoder;

namespace McKuro.ViewModels;

public sealed partial class AccountViewModel
{
    [ObservableProperty] private Bitmap? _phoneLoginQr;

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task WaitForPhoneLoginAsync(CancellationToken ct)
    {
        var accounts = _accounts;
        var generation = _loginGeneration;
        var game = AppServices.Games.Get(accounts.SelectedGame).Module.Profile.CommunityGameId
            ?? throw new NotSupportedException($"未配置库街区游戏编号: {accounts.SelectedGame}");
        KuroAccount? accepted = null;
        TokenStatus = null;
        try
        {
            await using var server = await PhoneLoginServer.StartAsync(game, VerifyAsync, ct);
            ct.ThrowIfCancellationRequested();
            using var stream = new MemoryStream(PngByteQRCodeHelper.GetQRCode(server.QrPayload, QRCodeGenerator.ECCLevel.M, 6));
            using var qr = new Bitmap(stream);
            PhoneLoginQr = qr;
            TokenStatus = LanguageService.Get("Account.PhoneApprovalWaiting");
            if (!await server.Completion && !ct.IsCancellationRequested)
                TokenStatus = LanguageService.Get("Account.TokenRejected");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
        catch (Exception ex) when (ex is OperationCanceledException or TimeoutException)
        {
            TokenStatus = LanguageService.Get("Account.PhoneApprovalExpired");
        }
        catch (Exception ex) when (ex is IOException or SocketException or NetworkInformationException or AuthenticationException
            or InvalidOperationException or CryptographicException or HttpRequestException or JsonException)
        {
            if (!ct.IsCancellationRequested) TokenStatus = LanguageService.Get("Account.PhoneApprovalFailed");
        }
        finally
        {
            PhoneLoginQr = null;
            if (ct.IsCancellationRequested && KuroLoginMethod == 2) TokenStatus = null;
        }
        if (accepted is not null && !ct.IsCancellationRequested && generation == _loginGeneration)
            await FinishTokenLoginAsync(accepted, generation);

        async Task<bool> VerifyAsync(PhoneLoginRequest request, CancellationToken requestCt)
        {
            var account = new KuroAccount { Token = request.Token, DeviceId = request.Did, IsTokenLogin = true };
            if (!await accounts.VerifyTokenAsync(AppServices.Kuro, account, requestCt, request.Uid)) return false;
            return await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || requestCt.IsCancellationRequested || generation != _loginGeneration
                    || !IsKuroLoginOpen || KuroLoginMethod != 2) return false;
                SaveVerifiedAccount(account);
                accepted = account;
                return true;
            });
        }
    }
}
