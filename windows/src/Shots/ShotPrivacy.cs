using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Kadraj.App;
using Kadraj.Models;
using Kadraj.Rendering;
using Kadraj.Shield;

namespace Kadraj.Shots
{
    /// <summary>
    /// Finds what nobody else should read in one screenshot, with the same eyes as the shield of a stream. Whoever has made it
    /// looks at it anyway, so what cannot be read stays as it is, unless a label tells what it is.
    /// </summary>
    sealed class ShotPrivacy
    {
        readonly ShotModel model;

        /// <summary>Somebody is looking.</summary>
        public bool IsSearching { get; private set; }
        public event Action Changed;

        public ShotPrivacy(ShotModel model)
        {
            this.model = model;
        }

        /// <summary>Hides what is private in the picture that is shown now, as one step. How many places are new; -1: there is another picture by now. Thread of the interface.</summary>
        public async Task<int> Hide()
        {
            Shot shot = model.Shot;
            IsSearching = true;
            Tell();
            try
            {
                List<Area> found = await Task.Run(() => Find(shot));
                // What somebody has in the hand or writes is a step of its own: the places come after it.
                while (model.IsDragging && model.Shot == shot) await Task.Delay(50);
                if (model.Shot != shot) return -1;
                found.RemoveAll(a => model.Edit.Marks.Exists(m => m.Kind == MarkKind.Hide && Holds(m.Area, a)));
                if (found.Count > 0) model.AddAll(found.ConvertAll(a =>
                {
                    ShotMark mark = model.NewMark(MarkKind.Hide);
                    mark.Area = a;
                    return mark;
                }));
                return found.Count;
            }
            finally
            {
                IsSearching = false;
                Tell();
            }
        }

        static bool Holds(Area whole, Area part)
        {
            return whole.Left <= part.Left + 1 && whole.Top <= part.Top + 1 && whole.Right >= part.Right - 1 && whole.Bottom >= part.Bottom - 1;
        }

        void Tell()
        {
            if (Changed != null) Changed();
        }

        /// <summary>In whole pixels of the picture. MTA threads.</summary>
        public static unsafe List<Area> Find(Shot shot)
        {
            PrivatePlaces places = PrivatePlaces.Create();
            if (places == null) throw new UserException(PrivatePlaces.CannotRead);
            places.HidesUnread = false;
            places.Own = NeverShown.Words;
            // Without the display nobody knows; most are like this one.
            places.Letters = shot.Source == null ? 1 : Maths.Sane(shot.Source.Scale, 0.5, 8, 1);
            byte[] light = new byte[shot.Width * shot.Height];
            Parallel.For(0, shot.Height, delegate(int y)
            {
                fixed (byte* from = shot.Pixels, to = light)
                {
                    byte* p = from + (long)y * shot.Width * 4, l = to + (long)y * shot.Width;
                    for (int x = 0; x < shot.Width; x++, p += 4) l[x] = (byte)((29 * p[0] + 150 * p[1] + 77 * p[2] + 128) >> 8);
                }
            });
            Area whole = new Area(0, 0, shot.Width, shot.Height);
            return places.Find(light, shot.Width, shot.Height).Select(p => p.Place.Outward().Intersect(whole)).Where(a => !a.IsEmpty).ToList();
        }
    }
}
