using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Pebble.Services
{
    public class JalaliDayCell
    {
        public int JalaliYear { get; set; }
        public int JalaliMonth { get; set; }
        public int JalaliDay { get; set; }
        public DateTime GregorianDate { get; set; }
        public bool IsToday { get; set; }
        public bool IsFriday { get; set; }
        public bool IsCurrentMonth { get; set; }
    }

    public static class JalaliCalendarHelper
    {
        private static readonly PersianCalendar Calendar = new PersianCalendar();

        private static readonly string[] MonthNames = new[]
        {
            "فروردین", "اردیبهشت", "خرداد",
            "تیر", "مرداد", "شهریور",
            "مهر", "آبان", "آذر",
            "دی", "بهمن", "اسفند"
        };

        private static readonly string[] WeekdayNames = new[]
        {
            "شنبه", "یکشنبه", "دوشنبه", "سه‌شنبه", "چهارشنبه", "پنج‌شنبه", "جمعه"
        };

        public static readonly string[] WeekdayShortLetters = new[]
        {
            "ش", "ی", "د", "س", "چ", "پ", "ج"
        };

        public static string ToPersianDigits(string input)
        {
            if (string.IsNullOrEmpty(input))
            {
                return input;
            }
            StringBuilder sb = new StringBuilder(input.Length);
            for (int i = 0; i < input.Length; i++)
            {
                char ch = input[i];
                if (ch >= '0' && ch <= '9')
                {
                    sb.Append((char)('\u06F0' + (ch - '0')));
                }
                else
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        public static string ToPersianDigits(int number)
        {
            return ToPersianDigits(number.ToString(CultureInfo.InvariantCulture));
        }

        public static void GetJalaliDate(DateTime date, out int year, out int month, out int day)
        {
            year = Calendar.GetYear(date);
            month = Calendar.GetMonth(date);
            day = Calendar.GetDayOfMonth(date);
        }

        public static string GetMonthName(int jalaliMonth)
        {
            if (jalaliMonth < 1 || jalaliMonth > 12)
            {
                return string.Empty;
            }
            return MonthNames[jalaliMonth - 1];
        }

        public static int GetSaturdayFirstDayIndex(DayOfWeek dow)
        {
            switch (dow)
            {
                case DayOfWeek.Saturday: return 0;
                case DayOfWeek.Sunday: return 1;
                case DayOfWeek.Monday: return 2;
                case DayOfWeek.Tuesday: return 3;
                case DayOfWeek.Wednesday: return 4;
                case DayOfWeek.Thursday: return 5;
                case DayOfWeek.Friday: return 6;
                default: return 0;
            }
        }

        public static string GetWeekdayName(DateTime date)
        {
            return WeekdayNames[GetSaturdayFirstDayIndex(date.DayOfWeek)];
        }

        public static string FormatShortJalali(DateTime date, bool includeYear)
        {
            int y, m, d;
            GetJalaliDate(date, out y, out m, out d);
            string baseText = string.Format("{0} {1}", ToPersianDigits(d), GetMonthName(m));
            if (includeYear)
            {
                return baseText + " " + ToPersianDigits(y);
            }
            return baseText;
        }

        public static string FormatFullJalali(DateTime date)
        {
            int y, m, d;
            GetJalaliDate(date, out y, out m, out d);
            return string.Format("{0} {1} {2} {3}",
                GetWeekdayName(date),
                ToPersianDigits(d),
                GetMonthName(m),
                ToPersianDigits(y));
        }

        public static string FormatMonthHeader(int jalaliYear, int jalaliMonth)
        {
            return string.Format("{0} {1}", GetMonthName(jalaliMonth), ToPersianDigits(jalaliYear));
        }

        public static string FormatGregorianSpanForJalaliMonth(int jalaliYear, int jalaliMonth)
        {
            DateTime first = Calendar.ToDateTime(jalaliYear, jalaliMonth, 1, 12, 0, 0, 0);
            int days = Calendar.GetDaysInMonth(jalaliYear, jalaliMonth);
            DateTime last = Calendar.ToDateTime(jalaliYear, jalaliMonth, days, 12, 0, 0, 0);

            string m1 = first.ToString("MMM", CultureInfo.InvariantCulture);
            string m2 = last.ToString("MMM", CultureInfo.InvariantCulture);
            if (first.Year != last.Year)
            {
                return string.Format("{0} {1} – {2} {3}", m1, first.Year, m2, last.Year);
            }
            if (m1 != m2)
            {
                return string.Format("{0} – {1} {2}", m1, m2, last.Year);
            }
            return string.Format("{0} {1}", m1, last.Year);
        }

        public static void AddMonths(ref int jalaliYear, ref int jalaliMonth, int delta)
        {
            int total = (jalaliYear * 12) + (jalaliMonth - 1) + delta;
            jalaliYear = total / 12;
            jalaliMonth = (total % 12) + 1;
            if (jalaliMonth <= 0)
            {
                jalaliMonth += 12;
                jalaliYear -= 1;
            }
        }

        public static List<JalaliDayCell> BuildMonthGrid(int jalaliYear, int jalaliMonth, DateTime todayLocal)
        {
            List<JalaliDayCell> cells = new List<JalaliDayCell>(42);
            int daysInMonth = Calendar.GetDaysInMonth(jalaliYear, jalaliMonth);
            DateTime firstGregorian = Calendar.ToDateTime(jalaliYear, jalaliMonth, 1, 12, 0, 0, 0);
            int leading = GetSaturdayFirstDayIndex(firstGregorian.DayOfWeek);

            // Previous month trailing days
            if (leading > 0)
            {
                int prevY = jalaliYear;
                int prevM = jalaliMonth;
                AddMonths(ref prevY, ref prevM, -1);
                int prevDays = Calendar.GetDaysInMonth(prevY, prevM);
                for (int i = leading - 1; i >= 0; i--)
                {
                    int d = prevDays - i;
                    DateTime g = Calendar.ToDateTime(prevY, prevM, d, 12, 0, 0, 0);
                    cells.Add(new JalaliDayCell
                    {
                        JalaliYear = prevY,
                        JalaliMonth = prevM,
                        JalaliDay = d,
                        GregorianDate = g.Date,
                        IsToday = g.Date == todayLocal.Date,
                        IsFriday = g.DayOfWeek == DayOfWeek.Friday,
                        IsCurrentMonth = false
                    });
                }
            }

            // Current month days
            for (int d = 1; d <= daysInMonth; d++)
            {
                DateTime g = Calendar.ToDateTime(jalaliYear, jalaliMonth, d, 12, 0, 0, 0);
                cells.Add(new JalaliDayCell
                {
                    JalaliYear = jalaliYear,
                    JalaliMonth = jalaliMonth,
                    JalaliDay = d,
                    GregorianDate = g.Date,
                    IsToday = g.Date == todayLocal.Date,
                    IsFriday = g.DayOfWeek == DayOfWeek.Friday,
                    IsCurrentMonth = true
                });
            }

            // Fill out remaining week row (multiple of 7)
            int remainder = cells.Count % 7;
            if (remainder != 0)
            {
                int needed = 7 - remainder;
                int nextY = jalaliYear;
                int nextM = jalaliMonth;
                AddMonths(ref nextY, ref nextM, 1);
                for (int d = 1; d <= needed; d++)
                {
                    DateTime g = Calendar.ToDateTime(nextY, nextM, d, 12, 0, 0, 0);
                    cells.Add(new JalaliDayCell
                    {
                        JalaliYear = nextY,
                        JalaliMonth = nextM,
                        JalaliDay = d,
                        GregorianDate = g.Date,
                        IsToday = g.Date == todayLocal.Date,
                        IsFriday = g.DayOfWeek == DayOfWeek.Friday,
                        IsCurrentMonth = false
                    });
                }
            }

            return cells;
        }
    }
}
