using Discord;
using Humanizer;
using Microsoft.Extensions.Logging;
using TaylorBot.Net.Commands;
using TaylorBot.Net.Commands.Discord.Program.Modules.Events.Coupons;
using TaylorBot.Net.Commands.Discord.Program.Modules.LastFm.Domain;
using TaylorBot.Net.Core.Colors;
using TaylorBot.Net.Core.Embed;
using TaylorBot.Net.Core.Globalization;
using TaylorBot.Net.Core.Logging;
using TaylorBot.Net.Core.Number;
using TaylorBot.Net.Core.Strings;
using TaylorBot.Net.Core.User;

namespace TaylorBot.Net.Commands.Discord.Program.Modules.LastFm.Commands;

public partial class LastFmEmbedFactory(
    ILogger<LastFmEmbedFactory> logger,
    LastFmPeriodStringMapper lastFmPeriodStringMapper,
    CommandMentioner mention,
    ICouponRepository couponRepository,
    TimeProvider timeProvider)
{
    public const string OutageCouponCode = "SORRYLASTFM";
    private static readonly DateTimeOffset OutageCouponEndUtc = new(year: 2026, month: 12, day: 11, hour: 0, minute: 0, second: 0, TimeSpan.Zero);

    public async Task TryAddOutageCouponRewardAsync(EmbedBuilder embed, RunContext context)
    {
        var now = timeProvider.GetUtcNow();
        if (now >= OutageCouponEndUtc)
            return;

        try
        {
            var coupon = await couponRepository.GetCouponAsync(OutageCouponCode);
            var nowUtc = now.UtcDateTime;
            if (coupon == null || nowUtc <= coupon.valid_from || nowUtc >= coupon.valid_until)
                return;

            if (coupon.used_count >= coupon.usage_limit)
                return;

            var createdAt = SnowflakeUtils.FromSnowflake(context.User.Id);
            if (createdAt.UtcDateTime > coupon.valid_from)
                return;

            var taypointAddResult = await couponRepository.RedeemCouponAsync(context.User, coupon);
            if (taypointAddResult == null)
                return;

            var format = TaylorBotFormats.BoldReadable;
            embed.AddField(
                "Sorry for the Last.fm outage! 🎁",
                $"""
                Thanks for your patience while Last.fm commands were down!
                You've been awarded {"taypoint".ToQuantity(coupon.taypoint_reward, format, TaylorBotCulture.Culture)} (you now have {taypointAddResult.taypoint_count.ToString(format, TaylorBotCulture.Culture)} 💰)
                """,
                inline: false);
        }
        catch (Exception e)
        {
            LogFailedToRedeemOutageCoupon(e, context.User.FormatLog());
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to auto-redeem Last.fm outage coupon for {User}")]
    private partial void LogFailedToRedeemOutageCoupon(Exception exception, string user);
    public EmbedResult CreateLastFmNoScrobbleErrorEmbedResult(LastFmUsername lastFmUsername, DiscordUser user, LastFmPeriod period)
    {
        return new(CreateBaseLastFmEmbed(lastFmUsername, user)
            .WithColor(TaylorBotColors.ErrorColor)
            .WithDescription(
                $"""
                This Last.fm account doesn't have scrobbles for period '{lastFmPeriodStringMapper.MapLastFmPeriodToReadableString(period)}' 🔍
                Start listening to a song and scrobble it to Last.fm so it shows up here!
                """)
        .Build());
    }

    public EmbedBuilder CreateBaseLastFmEmbed(LastFmUsername lastFmUsername, DiscordUser user)
    {
        return new EmbedBuilder().WithAuthor(
            name: lastFmUsername.Username,
            iconUrl: user.GetGuildAvatarUrlOrDefault(),
            url: lastFmUsername.LinkToProfile
        );
    }

    public async Task<EmbedResult> CreateLastFmNotSetEmbedResultAsync(DiscordUser user, RunContext context)
    {
        return new(EmbedFactory.CreateError(
            await mention.FormatAsync(context, $"""
            {user.Mention}'s Last.fm username is not set 🚫
            Last.fm can track your listening habits on any platform. You can create a Last.fm account by {"clicking here".DiscordMdLink("https://www.last.fm/join")}.
            You can then link it to TaylorBot with {mention.Slash("lastfm set")}.
            """)
        ));
    }

    private async Task<EmbedResult> CreateLastFmNotFoundEmbedResultAsync(LastFmUserNotFound notFound, RunContext context)
    {
        return new(EmbedFactory.CreateError(
            await mention.FormatAsync(context, $"""
            This Last.fm account ({notFound.Username}) can't be found 🚫
            Make sure the username set with {mention.Slash("lastfm set")} is an existing Last.fm account 👆
            """)
        ));
    }

    public async Task<EmbedResult> CreateLastFmErrorEmbedResultAsync(LastFmGenericErrorResult error, RunContext context)
    {
        if (error is LastFmUserNotFound notFound)
        {
            return await CreateLastFmNotFoundEmbedResultAsync(notFound, context);
        }

        return new(EmbedFactory.CreateError(
            $"""
            Last.fm returned an error. {(error.Error != null ? $"({error.Error}) " : string.Empty)}😢
            The site might be down. Try again later!
            """));
    }
}
