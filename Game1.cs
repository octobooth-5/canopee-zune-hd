using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace GitHubZune
{
    internal sealed class FeedItem
    {
        internal readonly bool IsPullRequest, IsOpen;
        internal readonly string Status, Reference, Title, Author, Updated, Excerpt;

        internal FeedItem(bool isPullRequest, bool isOpen, string status, string reference,
                          string title, string author, string updated, string excerpt)
        {
            IsPullRequest = isPullRequest;
            IsOpen = isOpen;
            Status = status;
            Reference = reference;
            Title = title;
            Author = author;
            Updated = updated;
            Excerpt = excerpt;
        }
    }

    internal interface IFeedRefresh
    {
        void Start();
        FeedUpdate TakeResult();
    }

    internal sealed class FeedUpdate
    {
        internal readonly FeedItem[] Items;
        internal readonly string Stamp, Error;

        internal FeedUpdate(FeedItem[] items, string stamp)
        {
            Items = items;
            Stamp = stamp;
        }

        internal FeedUpdate(string error)
        {
            Error = error;
        }
    }

    public class Game1 : Game
    {
        private const int ScreenWidth = 272;
        private const int ScreenHeight = 480;
        private const int Gutter = 16;
        private const int ContentWidth = ScreenWidth - 2 * Gutter;
        private const int Right = ScreenWidth - Gutter;
        private const int ListTop = 176;
        private const int RowPitch = 48;
        private const int DragThreshold = 8;
        private const float RowTitleScale = 1.05f;
        private const float DetailTitleScale = 1.42f;
        private const float TransitionSeconds = 0.24f;
        private const int SlideDistance = 13;
        private const int TitleParallax = 4;
        private const float FlingDecay = 2.6f;
        private const int BackGlyphSize = 34;
        private static readonly Rectangle Issues = new Rectangle(Gutter, 94, 96, 40);
        private static readonly Rectangle Pulls = new Rectangle(112, 94, 144, 40);
        private static readonly Rectangle Open = new Rectangle(Gutter, 135, 96, 39);
        private static readonly Rectangle Closed = new Rectangle(112, 135, 144, 39);
        private static readonly Rectangle Back = new Rectangle(Gutter - 8, 90, 60, 44);
        private static readonly Rectangle Refresh = new Rectangle(160, 62, ScreenWidth - 160, 30);
        private static readonly Color Ink = new Color(247, 247, 252);
        private static readonly Color Muted = new Color(168, 165, 171);
        private static readonly Color Dimmed = new Color(106, 103, 111);
        private static readonly Color Accent = new Color(128, 128, 199);
        private static readonly Color Hairline = new Color(44, 40, 47);

        private readonly List<FeedItem> visible = new List<FeedItem>();
        private readonly List<string> rowTitles = new List<string>();
        private readonly List<string> rowReferences = new List<string>();
        private readonly IFeedRefresh refresh;
        private FeedItem[] items;
        private string syncStatus = "non synchronis\u00e9";
        private bool refreshing, hasSynced;
        private SpriteBatch batch;
        private SpriteFont font, titleFont;
        private Texture2D pixel, backGlyph;
        private bool showPulls;
        private bool showOpen = true;
        private float transitionRemaining;
        private int slideDirection;
        private int drawOffset;
        private float drawBrightness;
        private string statusLabel, detailReference, detailMeta;
        private FeedItem detail;
        private string[] detailTitle, detailBody;

        private float scroll, velocity, indicatorTime;
        private bool tracking, dragging, stoppedFling;
        private int touchId;
        private Vector2 touchStart, touchLast;
        private float grabY, grabScroll;

        public Game1() : this(null)
        {
        }

        internal Game1(IFeedRefresh refresh)
        {
            this.refresh = refresh;
            items = refresh == null ? Snapshot.Items : new FeedItem[0];
            GraphicsDeviceManager graphics = new GraphicsDeviceManager(this);
            graphics.PreferredBackBufferWidth = ScreenWidth;
            graphics.PreferredBackBufferHeight = ScreenHeight;
            graphics.ApplyChanges();
            Content.RootDirectory = "Content";
        }

        protected override void LoadContent()
        {
            batch = new SpriteBatch(GraphicsDevice);
            font = Content.Load<SpriteFont>("Dashboard");
            titleFont = Content.Load<SpriteFont>("Title");
            pixel = new Texture2D(GraphicsDevice, 1, 1);
            pixel.SetData(new Color[] { Color.White });
            backGlyph = CreateBackGlyph(GraphicsDevice);
            UpdateStatusLabel();
            ApplyFilters();
        }

        protected override void UnloadContent()
        {
            if (backGlyph != null) backGlyph.Dispose();
            if (pixel != null) pixel.Dispose();
            if (batch != null) batch.Dispose();
        }

        protected override void Update(GameTime gameTime)
        {
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            transitionRemaining = Math.Max(0, transitionRemaining - dt);
            if (refreshing) PollRefresh();

            bool seen = false;
            foreach (TouchLocation touch in TouchPanel.GetState())
            {
                if (tracking ? touch.Id != touchId : touch.State != TouchLocationState.Pressed) continue;
                seen = true;
                HandleTouch(touch, dt);
                break;
            }
            // Treat a vanished contact as a release.
            if (tracking && !seen) EndTouch();
            if (!dragging) Coast(dt);
            indicatorTime = Math.Max(0, indicatorTime - dt);
            base.Update(gameTime);
        }

        private void HandleTouch(TouchLocation touch, float dt)
        {
            Vector2 position = touch.Position;
            if (touch.State == TouchLocationState.Pressed)
            {
                tracking = true;
                touchId = touch.Id;
                touchStart = touchLast = position;
                stoppedFling = Math.Abs(velocity) > 60 || scroll < -1 || scroll > MaxScroll + 1;
                velocity = 0;
                dragging = false;
                return;
            }

            touchLast = position;
            if (!dragging && detail == null && touchStart.Y >= ListTop &&
                Math.Abs(position.Y - touchStart.Y) > DragThreshold)
            {
                // Anchor just past the slop so the list then tracks the finger exactly.
                dragging = true;
                grabY = touchStart.Y + Math.Sign(position.Y - touchStart.Y) * DragThreshold;
                grabScroll = scroll;
            }
            if (dragging)
            {
                float previous = scroll;
                scroll = RubberBand(grabScroll - (position.Y - grabY));
                if (dt > 0 && (touch.State != TouchLocationState.Released || scroll != previous))
                    velocity = 0.4f * velocity + 0.6f * (scroll - previous) / dt;
                indicatorTime = 0.8f;
            }
            // The release position still counts as the last move.
            if (touch.State == TouchLocationState.Released) EndTouch();
        }

        private void EndTouch()
        {
            tracking = false;
            if (dragging) dragging = false;
            else if (!stoppedFling) Tap((int)touchStart.X, (int)touchStart.Y);
            velocity = MathHelper.Clamp(velocity, -3200, 3200);
        }

        private float MaxScroll
        {
            get { return Math.Max(0, visible.Count * RowPitch + 12 - (ScreenHeight - ListTop)); }
        }

        private float RubberBand(float target)
        {
            if (target < 0) return target * 0.45f;
            float max = MaxScroll;
            return target > max ? max + (target - max) * 0.45f : target;
        }

        private void Coast(float dt)
        {
            float max = MaxScroll;
            if (scroll < 0 || scroll > max)
            {
                float bound = scroll < 0 ? 0 : max;
                velocity *= (float)Math.Exp(-dt * 18);
                scroll += velocity * dt;
                scroll += (bound - scroll) * Math.Min(1, dt * 12);
                if (Math.Abs(scroll - bound) < 0.5f && Math.Abs(velocity) < 20)
                {
                    scroll = bound;
                    velocity = 0;
                }
                indicatorTime = Math.Max(indicatorTime, 0.4f);
            }
            else if (velocity != 0)
            {
                scroll += velocity * dt;
                velocity *= (float)Math.Exp(-dt * FlingDecay);
                if (Math.Abs(velocity) < 10) velocity = 0;
                indicatorTime = Math.Max(indicatorTime, 0.6f);
            }
        }

        private void Tap(int x, int y)
        {
            if (refresh != null && Refresh.Contains(x, y))
            {
                if (!refreshing)
                {
                    refresh.Start();
                    refreshing = true;
                    syncStatus = "chargement...";
                    UpdateStatusLabel();
                }
                return;
            }
            if (detail != null)
            {
                if (Back.Contains(x, y))
                {
                    detail = null;
                    SlideIn(-1);
                }
                return;
            }
            if (Issues.Contains(x, y) || Pulls.Contains(x, y))
            {
                bool pulls = Pulls.Contains(x, y);
                ChangeFilters(pulls, showOpen, pulls ? 1 : -1);
            }
            else if (Open.Contains(x, y) || Closed.Contains(x, y))
            {
                bool open = Open.Contains(x, y);
                ChangeFilters(showPulls, open, open ? -1 : 1);
            }
            else if (y >= ListTop)
            {
                for (int i = 0; i < visible.Count; i++)
                {
                    if (!Row(i).Contains(x, y)) continue;
                    detail = visible[i];
                    detailReference = Fit(detail.Reference, ContentWidth, 0.9f);
                    detailMeta = Fit(detail.Updated + "  /  " + detail.Author, ContentWidth, 0.82f);
                    detailTitle = Wrap(detail.Title, ContentWidth, DetailTitleScale, 3);
                    detailBody = Wrap(detail.Excerpt, ContentWidth, 0.95f, 8);
                    SlideIn(1);
                    break;
                }
            }
        }

        private void PollRefresh()
        {
            FeedUpdate update = refresh.TakeResult();
            if (update == null) return;
            refreshing = false;
            if (update.Error != null)
            {
                syncStatus = update.Error;
                UpdateStatusLabel();
                return;
            }
            items = update.Items;
            hasSynced = true;
            syncStatus = update.Stamp;
            UpdateStatusLabel();
            // Keep the scroll position; Coast springs back if the list became shorter.
            ApplyFilters();
        }

        private void UpdateStatusLabel()
        {
            string status = refresh == null ? Snapshot.Stamp : syncStatus;
            statusLabel = Fit(Snapshot.Scope + "  /  " + status, 150, 0.85f);
        }

        private void SlideIn(int direction)
        {
            slideDirection = direction;
            transitionRemaining = TransitionSeconds;
        }

        private void ChangeFilters(bool pulls, bool open, int direction)
        {
            if (showPulls == pulls && showOpen == open)
            {
                // Tapping the active filter glides back to the top.
                if (scroll > 0) velocity = -scroll * FlingDecay - 12;
                return;
            }
            SlideIn(direction);
            showPulls = pulls;
            showOpen = open;
            scroll = velocity = 0;
            ApplyFilters();
        }

        private void ApplyFilters()
        {
            visible.Clear();
            rowTitles.Clear();
            rowReferences.Clear();
            foreach (FeedItem item in items)
            {
                if (item.IsPullRequest != showPulls || item.IsOpen != showOpen) continue;
                visible.Add(item);
                rowTitles.Add(Fit(item.Title, ContentWidth, RowTitleScale));
                rowReferences.Add(Fit(item.Reference, ContentWidth, 0.8f));
            }
        }

        protected override void Draw(GameTime gameTime)
        {
            GraphicsDevice.Clear(Color.Black);
            batch.Begin();
            float remaining = transitionRemaining / TransitionSeconds;
            drawOffset = (int)Math.Round(SlideDistance * slideDirection * remaining * remaining);
            drawBrightness = 1 - 0.62f * remaining;

            if (detail == null)
            {
                DrawRows();
                batch.Draw(pixel, new Rectangle(0, 0, ScreenWidth, ListTop), Color.Black);
                DrawFilters();
            }
            else DrawDetail();

            // The oversized title runs off the right edge and travels further than the content.
            string title = detail == null ? "canop\u00e9e" : detail.IsPullRequest ? "pull request" : "issue";
            batch.DrawString(titleFont, title, new Vector2(Gutter - 6 + drawOffset * TitleParallax, -24),
                             FadeIn(Ink));

            drawOffset = 0;
            drawBrightness = 1;
            Text(statusLabel, Gutter, 76, 0.85f, Muted);
            if (refresh != null) RightText("actualiser", Right, 74, 1, refreshing ? Dimmed : Accent);
            batch.End();
            base.Draw(gameTime);
        }

        private void DrawFilters()
        {
            Section(Issues, "issues", !showPulls);
            Section(Pulls, "pull requests", showPulls);
            Text("ouvertes", Open.X, 145, 0.96f, showOpen ? Accent : Muted);
            Text("ferm\u00e9es", Closed.X, 145, 0.96f, showOpen ? Muted : Accent);
            Rule(174);
            DrawScrollIndicator();
        }

        private void DrawRows()
        {
            if (visible.Count == 0)
            {
                string empty = refresh != null && !hasSynced ? "Aucune donn\u00e9e charg\u00e9e" : "Aucun r\u00e9sultat";
                Text(empty, Gutter, 190, 1, Muted);
                return;
            }
            int first = Math.Max(0, (int)Math.Floor(scroll / RowPitch) - 1);
            for (int i = first; i < visible.Count; i++)
            {
                Rectangle row = Row(i);
                if (row.Y > ScreenHeight) break;
                Text(rowTitles[i], row.X, row.Y + 3, RowTitleScale, Ink);
                Text(rowReferences[i], row.X, row.Y + 24, 0.8f, Muted);
                Rule(row.Bottom);
            }
        }

        private void DrawScrollIndicator()
        {
            float max = MaxScroll;
            float alpha = Math.Min(1, indicatorTime / 0.3f);
            if (max <= 0 || alpha <= 0) return;
            int view = ScreenHeight - ListTop;
            float content = view + max;
            float stretch = scroll < 0 ? -scroll : scroll > max ? scroll - max : 0;
            int thumb = (int)Math.Max(18, view * view / content - stretch);
            float progress = MathHelper.Clamp(scroll / max, 0, 1);
            int y = ListTop + (int)Math.Round((view - thumb) * progress);
            Color color = new Color((byte)(Muted.R * alpha), (byte)(Muted.G * alpha), (byte)(Muted.B * alpha));
            batch.Draw(pixel, new Rectangle(ScreenWidth - 7, y, 3, thumb), color);
        }

        private void DrawDetail()
        {
            batch.Draw(backGlyph, new Vector2(Gutter + drawOffset, 96), FadeIn(Ink));
            Rule(132);
            Text(detailReference, Gutter, 145, 0.9f, Muted);
            Text(detail.Status, Gutter, 167, 0.9f, Accent);
            for (int i = 0; i < detailTitle.Length; i++)
                Text(detailTitle[i], Gutter, 195 + 28 * i, DetailTitleScale, Ink);

            int metaY = 204 + 28 * detailTitle.Length;
            Text(detailMeta, Gutter, metaY, 0.82f, Muted);
            Rule(metaY + 23);
            for (int i = 0; i < detailBody.Length; i++)
                Text(detailBody[i], Gutter, metaY + 34 + 19 * i, 0.95f, Ink);
        }

        private Rectangle Row(int i)
        {
            return new Rectangle(Gutter, ListTop + 4 + i * RowPitch - (int)Math.Round(scroll), ContentWidth, RowPitch - 2);
        }

        private static Texture2D CreateBackGlyph(GraphicsDevice device)
        {
            // White ring with a left arrow, antialiased analytically.
            const float center = BackGlyphSize / 2f;
            Color[] data = new Color[BackGlyphSize * BackGlyphSize];
            for (int y = 0; y < BackGlyphSize; y++)
            {
                for (int x = 0; x < BackGlyphSize; x++)
                {
                    float px = x + 0.5f, py = y + 0.5f;
                    float ring = Math.Abs((float)Math.Sqrt((px - center) * (px - center) + (py - center) * (py - center)) - 15.5f) - 0.9f;
                    float shaft = Segment(px, py, 10.5f, center, 24, center) - 1;
                    float upper = Segment(px, py, 10.5f, center, 17, center - 6.5f) - 1;
                    float lower = Segment(px, py, 10.5f, center, 17, center + 6.5f) - 1;
                    float distance = Math.Min(Math.Min(ring, shaft), Math.Min(upper, lower));
                    byte alpha = (byte)(255 * MathHelper.Clamp(0.5f - distance, 0, 1));
                    data[y * BackGlyphSize + x] = new Color(255, 255, 255, alpha);
                }
            }
            Texture2D texture = new Texture2D(device, BackGlyphSize, BackGlyphSize);
            texture.SetData(data);
            return texture;
        }

        private static float Segment(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay;
            float t = MathHelper.Clamp(((px - ax) * dx + (py - ay) * dy) / (dx * dx + dy * dy), 0, 1);
            float ex = px - ax - t * dx, ey = py - ay - t * dy;
            return (float)Math.Sqrt(ex * ex + ey * ey);
        }

        private void Section(Rectangle area, string label, bool active)
        {
            Text(label, area.X, area.Y + 3, 1.45f, active ? Ink : Muted);
            if (active) Box(new Rectangle(area.X, area.Bottom - 4, 24, 2), Accent);
        }

        private void Rule(int y)
        {
            Box(new Rectangle(Gutter, y, ContentWidth, 1), Hairline);
        }

        private void Box(Rectangle rect, Color color)
        {
            rect.X += drawOffset;
            batch.Draw(pixel, rect, FadeIn(color));
        }

        private void Text(string text, float x, float y, float scale, Color color)
        {
            batch.DrawString(font, text, new Vector2((int)x + drawOffset, (int)y), FadeIn(color), 0,
                             Vector2.Zero, scale, SpriteEffects.None, 0);
        }

        private Color FadeIn(Color color)
        {
            // Fade toward the black background without changing the sprite blend mode.
            if (drawBrightness == 1) return color;
            return new Color((byte)(color.R * drawBrightness), (byte)(color.G * drawBrightness),
                             (byte)(color.B * drawBrightness));
        }

        private void RightText(string text, float x, float y, float scale, Color color)
        {
            Text(text, x - font.MeasureString(text).X * scale, y, scale, color);
        }

        private string Fit(string text, float width, float scale)
        {
            if (font.MeasureString(text).X * scale <= width) return text;
            int count = FittingPrefix(text, width, scale, "...");
            return text.Substring(0, count).TrimEnd() + "...";
        }

        private int FittingPrefix(string text, float width, float scale, string suffix)
        {
            int low = 0;
            int high = text.Length;
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (font.MeasureString(text.Substring(0, mid) + suffix).X * scale <= width) low = mid;
                else high = mid - 1;
            }
            return low;
        }

        private string[] Wrap(string text, float width, float scale, int maxLines)
        {
            List<string> lines = new List<string>();
            while (text.Length > 0 && lines.Count < maxLines)
            {
                if (lines.Count == maxLines - 1)
                {
                    lines.Add(Fit(text, width, scale));
                    break;
                }
                int count = FittingPrefix(text, width, scale, "");
                if (count < text.Length)
                {
                    int space = text.LastIndexOf(' ', count);
                    if (space > 0) count = space;
                }
                count = Math.Max(1, count);
                lines.Add(text.Substring(0, count).TrimEnd());
                text = text.Substring(count).TrimStart();
            }
            return lines.ToArray();
        }
    }
}
