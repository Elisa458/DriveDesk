using Microsoft.EntityFrameworkCore;

namespace DriveDesk.Data;

public static class Seeder
{
    public static void Seed(AppDbContext db)
    {
        if (db.Users.Any()) return;

        var rng = new Random(42);
        var today = DateTime.Today;

        // Тестовые ФИО: все разные, с согласованными формами рода
        string[] studentNames =
        {
            "Андреев Павел Сергеевич", "Антонова Елена Викторовна", "Белов Артём Николаевич",
            "Богданова Алина Игоревна", "Васильев Кирилл Олегович", "Виноградова Мария Андреевна",
            "Гончаров Денис Александрович", "Громова Ксения Павловна", "Дмитриев Егор Михайлович",
            "Ермакова Дарья Сергеевна", "Жуков Илья Владимирович", "Зайцева Полина Дмитриевна",
            "Исаев Роман Анатольевич", "Карпова Анастасия Юрьевна", "Крылов Максим Евгеньевич",
            "Лазарева Виктория Алексеевна", "Мельников Артур Романович", "Назарова Светлана Игоревна",
            "Орлов Никита Владиславович", "Павлова Екатерина Олеговна", "Романов Тимур Валерьевич",
            "Савченко Анна Петровна", "Тихонов Глеб Андреевич", "Ушакова Юлия Николаевна",
            "Фёдоров Станислав Игоревич", "Харитонова Алёна Максимовна", "Цветков Владимир Артёмович",
            "Шевченко Ольга Викторовна", "Яковлев Данил Сергеевич", "Ковальчук Вера Анатольевна"
        };
        // 8 инструкторов (вождение: у каждого своя машина и категория) и 2 преподавателя (теория)
        string[] staffNames =
        {
            "Иванов Алексей Петрович", "Кузнецов Дмитрий Андреевич",                                   // A
            "Морозов Сергей Николаевич", "Новиков Андрей Викторович",
            "Соколов Владимир Игоревич", "Лебедев Олег Михайлович",                                    // B
            "Козлов Игорь Анатольевич",                                                                // C
            "Орехов Виктор Степанович",                                                                // D
            "Смирнова Татьяна Ивановна", "Лукашевич Елена Петровна"                                    // преподаватели
        };
        string[] codes = { "29", "33", "44", "25" };
        string Phone(int baseN, int i) => $"+375{codes[i % 4]}{baseN + i * 137}";

        // ВНИМАНИЕ: часы ориентировочные, перед защитой сверить с программой подготовки
        var cats = new[]
        {
            new Category { Code = "A", TheoryHours = 20, DrivingHours = 18, PriceKop = 60000 },
            new Category { Code = "B", TheoryHours = 30, DrivingHours = 36, PriceKop = 120000 },
            new Category { Code = "C", TheoryHours = 30, DrivingHours = 40, PriceKop = 160000 },
            new Category { Code = "D", TheoryHours = 30, DrivingHours = 40, PriceKop = 180000 },
        };

        var vehicles = new[]
        {
            new Vehicle { Model = "Honda CB 400", PlateNumber = "2101 AB-7", Transmission = "МКПП", Category = cats[0] },
            new Vehicle { Model = "Suzuki GS 500", PlateNumber = "2202 KM-7", Transmission = "МКПП", Category = cats[0] },
            new Vehicle { Model = "Lada Granta", PlateNumber = "1100 EH-7", Transmission = "МКПП", Category = cats[1] },
            new Vehicle { Model = "Renault Logan", PlateNumber = "1211 KM-7", Transmission = "МКПП", Category = cats[1] },
            new Vehicle { Model = "Skoda Rapid", PlateNumber = "1322 PT-7", Transmission = "АКПП", Category = cats[1] },
            new Vehicle { Model = "Kia Rio", PlateNumber = "1433 XO-7", Transmission = "МКПП", Category = cats[1] },
            new Vehicle { Model = "МАЗ-5336", PlateNumber = "3301 MM-7", Transmission = "МКПП", Category = cats[2] },
            new Vehicle { Model = "МАЗ-103", PlateNumber = "4401 CT-7", Transmission = "МКПП", Category = cats[3] },
        };

        var staff = new List<Instructor>();
        for (int i = 0; i < 8; i++)
            staff.Add(new Instructor { FullName = staffNames[i], Phone = Phone(2000000, i), Kind = StaffKind.Instructor, Vehicle = vehicles[i] });
        for (int i = 8; i < 10; i++)
            staff.Add(new Instructor { FullName = staffNames[i], Phone = Phone(2000000, i), Kind = StaffKind.Teacher });

        var groups = new[]
        {
            new StudyGroup { Name = "A-26-01", Category = cats[0], StartDate = today.AddDays(-30) },
            new StudyGroup { Name = "B-26-01", Category = cats[1], StartDate = today.AddDays(-80) },
            new StudyGroup { Name = "B-26-02", Category = cats[1], StartDate = today.AddDays(-60) },
            new StudyGroup { Name = "B-26-03", Category = cats[1], StartDate = today.AddDays(-40) },
            new StudyGroup { Name = "C-26-01", Category = cats[2], StartDate = today.AddDays(-50) },
            new StudyGroup { Name = "D-26-01", Category = cats[3], StartDate = today.AddDays(-45) },
        };
        // какой группе принадлежит курсант (4 + 5 + 5 + 6 + 5 + 5 = 30)
        int[] groupOf = { 0, 0, 0, 0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 3, 3, 3, 3, 3, 3, 4, 4, 4, 4, 4, 5, 5, 5, 5, 5 };

        // инструктор подбирается по категории группы
        Instructor InstructorFor(int i, int group) => group switch
        {
            0 => staff[i % 2],
            1 or 2 or 3 => staff[2 + i % 4],
            4 => staff[6],
            _ => staff[7]
        };

        var students = Enumerable.Range(0, 30).Select(i =>
        {
            var g = groups[groupOf[i]];
            return new Student
            {
                FullName = studentNames[i],
                Phone = Phone(3000000, i),
                BirthDate = today.AddYears(-(18 + rng.Next(0, 15))).AddDays(-rng.Next(365)),
                Group = g,
                Instructor = InstructorFor(i, groupOf[i]),
                EnrollDate = g.StartDate,
                MedicalValidUntil = today.AddMonths(rng.Next(3, 15))
            };
        }).ToList();

        var users = new List<User> { MakeUser("admin", "Admin123", Role.Admin, false) };
        for (int i = 0; i < 8; i++)
        {
            var u = MakeUser($"instr{i + 1:00}", "Instr1234", Role.Instructor, true);
            u.Instructor = staff[i];
            users.Add(u);
        }
        for (int i = 0; i < 2; i++)
        {
            var u = MakeUser($"teach{i + 1:00}", "Teach1234", Role.Instructor, true);
            u.Instructor = staff[8 + i];
            users.Add(u);
        }
        for (int i = 0; i < 10; i++)
        {
            var u = MakeUser($"student{i + 1:00}", "Student123", Role.Student, true);
            u.Student = students[i];
            users.Add(u);
        }

        // Занятия по вождению: по три в день (9:00, 12:00, 15:00), поэтому пересечений нет.
        // Теорию добавит администратор (занятия теории проводятся для групп).
        string[] comments =
        {
            "Хорошо справился с парковкой, следить за зеркалами.",
            "Уверенное движение в городе, поработать над перестроением.",
            "Нужно больше практики на подъёмах."
        };
        // занятия по будням: по умолчанию у сотрудников суббота и воскресенье выходные
        var wd = Enumerable.Range(-20, 40).Select(i => today.AddDays(i))
                           .Where(x => x.DayOfWeek != DayOfWeek.Saturday && x.DayOfWeek != DayOfWeek.Sunday).ToList();
        int firstDay = wd.FindIndex(x => x >= today) - 7;
        var lessons = new List<Lesson>();
        for (int k = 0; k < 40; k++)
        {
            var s = students[k % 30];
            var start = wd[firstDay + k / 3].AddHours(9 + (k % 3) * 3);
            bool past = start < DateTime.Now;
            var status = !past ? LessonStatus.Planned
                       : k % 11 == 0 ? LessonStatus.Cancelled
                       : k % 13 == 5 ? LessonStatus.Missed
                       : LessonStatus.Done;
            lessons.Add(new Lesson
            {
                Student = s,
                Instructor = s.Instructor,
                Vehicle = s.Instructor!.Vehicle,
                Type = LessonType.Driving,
                StartTime = start,
                DurationMin = k % 3 == 0 ? 90 : 60,
                Status = status,
                Comment = status == LessonStatus.Done && k % 3 == 1 ? comments[k % comments.Length] : null
            });
        }

        // Экзамены не засеваются: зачёты и ГАИ доступны только после полного обучения, их добавляет администратор.
        var exams = new List<Exam>();

        db.Categories.AddRange(cats);
        db.Groups.AddRange(groups);
        db.Vehicles.AddRange(vehicles);
        db.Instructors.AddRange(staff);
        db.Students.AddRange(students);
        db.Users.AddRange(users);
        db.Lessons.AddRange(lessons);
        db.Exams.AddRange(exams);
        db.AuditLogs.Add(new AuditLog { Action = "Init", Entity = "Database", Details = "Создана БД и тестовые данные", Timestamp = DateTime.Now });
        db.SaveChanges();
    }

    /// <summary>Тестовые оплаты (один раз): у каждого четвёртого курсанта остаётся долг.</summary>
    public static void SeedPayments(AppDbContext db)
    {
        if (db.Payments.Any() || !db.Students.Any()) return;
        if (db.AuditLogs.Any(a => a.Action == "SeedPayments")) return;

        var today = DateTime.Today;
        var students = db.Students.Include(s => s.Group).ThenInclude(g => g.Category)
                         .OrderBy(s => s.Id).ToList();
        for (int i = 0; i < students.Count; i++)
        {
            var s = students[i];
            long price = s.Group.Category.PriceKop;
            if (price <= 0) continue;
            var d1 = s.EnrollDate.AddDays(3);
            if (d1 > today) d1 = today;

            if (i % 4 == 3)   // частичная оплата: остаётся долг
            {
                db.Payments.Add(new Payment { Student = s, Date = d1, AmountKop = price * 60 / 100, Note = "Первый взнос" });
            }
            else
            {
                var d2 = s.EnrollDate.AddDays(30);
                if (d2 > today) d2 = today;
                long half = price / 2;
                db.Payments.Add(new Payment { Student = s, Date = d1, AmountKop = half, Note = "Первый взнос" });
                db.Payments.Add(new Payment { Student = s, Date = d2, AmountKop = price - half, Note = "Второй взнос" });
            }
        }
        db.AuditLogs.Add(new AuditLog { Action = "SeedPayments", Entity = "Payment", Details = "Тестовые оплаты", Timestamp = DateTime.Now });
        db.SaveChanges();
    }

    /// <summary>
    /// Тестовые занятия теории (один раз). Для каждой группы проведено больше половины часов теории
    /// (иначе курсанты не могли бы записаться на вождение), плюс несколько будущих занятий.
    /// В единственной аудитории три занятия в день: 15:30, 17:00 и 18:30, пересечений нет.
    /// </summary>
    public static void SeedTheory(AppDbContext db)
    {
        if (db.TheorySessions.Any()) return;
        if (db.AuditLogs.Any(a => a.Action == "SeedTheory")) return;

        var teachers = db.Instructors.Where(i => i.Kind == StaffKind.Teacher).OrderBy(i => i.Id).ToList();
        var groups = db.Groups.Include(g => g.Category).OrderBy(g => g.Id).ToList();
        if (teachers.Count == 0 || groups.Count == 0) return;

        var today = DateTime.Today;
        var now = DateTime.Now;
        var medic = teachers.Count > 1 ? teachers[1] : teachers[0];
        string[] topics =
        {
            "ПДД: дорожные знаки", "ПДД: проезд перекрёстков", "ПДД: обгон и опережение",
            "Основы безопасного управления", "ПДД: остановка и стоянка", "ПДД: сигналы и маневрирование"
        };
        var slots = new[] { TimeSpan.FromHours(15.5), TimeSpan.FromHours(17), TimeSpan.FromHours(18.5) };
        var used = new Dictionary<DateTime, int>();
        var list = new List<TheorySession>();

        TheorySession Make(Instructor t, string topic, DateTime start, IEnumerable<StudyGroup> gs) => new()
        {
            Teacher = t,
            Topic = topic,
            StartTime = start,
            DurationMin = 90,
            Status = start.AddMinutes(90) <= now ? LessonStatus.Done : LessonStatus.Planned,
            Groups = gs.Select(g => new TheorySessionGroup { Group = g }).ToList()
        };

        // ближайший будний день со свободным окном в аудитории
        bool TryPlace(DateTime from, DateTime until, out DateTime start)
        {
            for (var day = from.Date; day <= until.Date; day = day.AddDays(1))
            {
                if (day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday) continue;
                used.TryGetValue(day, out int n);
                if (n >= slots.Length) continue;
                used[day] = n + 1;
                start = day + slots[n];
                return true;
            }
            start = default;
            return false;
        }

        // «Первая помощь»: одно занятие сразу для нескольких групп, ведёт отдельный преподаватель
        var bGroups = groups.Where(g => g.Category.Code == "B").ToList();
        if (bGroups.Count > 0)
        {
            if (TryPlace(today.AddDays(-14), today.AddDays(-4), out var s1)) list.Add(Make(medic, "Первая помощь", s1, bGroups));
            if (TryPlace(today.AddDays(8), today.AddDays(25), out var s2)) list.Add(Make(medic, "Первая помощь", s2, bGroups));
        }

        for (int gi = 0; gi < groups.Count; gi++)
        {
            var g = groups[gi];
            var teacher = teachers[gi % teachers.Count];

            // прошедшие занятия после начала обучения группы: больше половины часов теории
            int need = (int)Math.Ceiling(g.Category.TheoryHours * 0.5 * 60 / 90.0) + 2;
            var cursor = g.StartDate.Date.AddDays(1);
            for (int i = 0; i < need && TryPlace(cursor, today.AddDays(-3), out var start); i++)
            {
                list.Add(Make(teacher, topics[(gi + i) % topics.Length], start, new[] { g }));
                cursor = start.Date.AddDays(1);
            }

            // будущие занятия
            cursor = today.AddDays(1);
            for (int i = 0; i < 4 && TryPlace(cursor, today.AddDays(40), out var start); i++)
            {
                list.Add(Make(teacher, topics[(gi + i + 2) % topics.Length], start, new[] { g }));
                cursor = start.Date.AddDays(2);
            }
        }

        db.TheorySessions.AddRange(list);
        db.AuditLogs.Add(new AuditLog { Action = "SeedTheory", Entity = "Lesson", Details = "Тестовые занятия теории", Timestamp = DateTime.Now });
        db.SaveChanges();
    }

    /// <summary>Тестовая блокировка (один раз): у второго инструктора отпуск на следующей неделе.</summary>
    public static void SeedBlocks(AppDbContext db)
    {
        if (db.StaffBlocks.Any()) return;
        if (db.AuditLogs.Any(a => a.Action == "SeedBlocks")) return;
        var staff = db.Instructors.Where(i => i.Kind == StaffKind.Instructor).OrderBy(i => i.Id).Skip(1).FirstOrDefault();
        if (staff == null) return;

        var start = DateTime.Today.AddDays(10);
        db.StaffBlocks.Add(new StaffBlock { StaffId = staff.Id, StartTime = start, EndTime = start.AddDays(7), Reason = "Отпуск" });
        db.AuditLogs.Add(new AuditLog { Action = "SeedBlocks", Entity = "Block", Details = "Тестовая блокировка", Timestamp = DateTime.Now });
        db.SaveChanges();
    }

    private static User MakeUser(string login, string password, Role role, bool mustChange)
    {
        var (hash, salt) = Services.PasswordHasher.Hash(password);
        return new User { Login = login, PasswordHash = hash, Salt = salt, Role = role, MustChangePassword = mustChange };
    }
}
