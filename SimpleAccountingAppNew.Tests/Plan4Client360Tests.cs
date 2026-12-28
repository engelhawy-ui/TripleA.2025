// Plan4Client360Tests.cs
// [خطة 4 — مسار 3/20] اختبارات ملف العميل 360 درجة:
// منطق تجميعي نقي من DTOs اصطناعية فقط، بلا قاعدة بيانات
// ولا ملفات ولا بيانات حقيقية.
using System;
using System.Collections.Generic;
using System.Linq;
using SimpleAccountingAppNew.Services.Plan4.Client360;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    public class Plan4Client360Tests
    {
        private static readonly DateTime AsOf = new(2026, 12, 27);

        private static Client360Options Options(
            int dueSoon = 7, int licenseWarn = 60,
            int documentWarn = 30, int recent = 20) => new()
            {
                AsOf = AsOf,
                DueSoonDays = dueSoon,
                LicenseExpiryWarningDays = licenseWarn,
                DocumentExpiryWarningDays = documentWarn,
                RecentActivityLimit = recent
            };

        private static Client360Input Input(
            bool active = true,
            IReadOnlyList<Client360ContractDto>? contracts = null,
            IReadOnlyList<Client360LicenseDto>? licenses = null,
            IReadOnlyList<Client360ProjectDto>? projects = null,
            IReadOnlyList<Client360BalanceDto>? balances = null,
            IReadOnlyList<Client360ActivityDto>? activities = null,
            IReadOnlyList<Client360DocumentDto>? documents = null,
            IReadOnlyList<Client360DueItemDto>? dues = null) => new()
            {
                Client = new Client360ClientDto
                {
                    Id = "C-TEST",
                    Code = "T-1",
                    Name = "عميل اختبار",
                    IsActive = active
                },
                Contracts = contracts,
                Licenses = licenses,
                Projects = projects,
                Balances = balances,
                Activities = activities,
                Documents = documents,
                DueItems = dues
            };

        private static Client360ContractDto Contract(
            string id, decimal total, decimal paid,
            Client360ContractStatus status =
                Client360ContractStatus.Active,
            string currency = "EGP") => new()
            {
                Id = id,
                Number = id,
                Title = "عقد " + id,
                Status = status,
                TotalAmount = total,
                PaidAmount = paid,
                Currency = currency
            };

        [Fact]
        public void EmptyInput_ProducesEmptyProfileWithoutAlerts()
        {
            var profile = Client360Aggregator.Build(Input(), Options());

            Assert.Equal(AsOf, profile.AsOfDate);
            Assert.Equal(Client360AttentionLevel.None,
                profile.AttentionLevel);
            Assert.Equal(0, profile.Contracts.TotalCount);
            Assert.Equal(0, profile.Licenses.TotalCount);
            Assert.Equal(0, profile.Projects.TotalCount);
            Assert.Equal(0, profile.Balances.LineCount);
            Assert.Equal(0, profile.Activities.TotalCount);
            Assert.Equal(0, profile.Documents.TotalCount);
            Assert.Equal(0, profile.Dues.TotalCount);
            Assert.Empty(profile.Alerts);
            Assert.Empty(profile.DataIssues);
            Assert.Null(profile.Activities.LastActivityAt);
            Assert.Null(profile.Dues.NextDueDate);
            Assert.Null(profile.Licenses.NearestExpiryDate);
            Assert.Null(profile.Projects.AverageProgressPercent);
        }

        [Fact]
        public void NullInput_Throws()
        {
            Assert.Throws<ArgumentNullException>(
                () => Client360Aggregator.Build(null!, Options()));
        }

        [Fact]
        public void Contracts_DraftAndCancelledExcludedFromMoney()
        {
            var profile = Client360Aggregator.Build(Input(contracts: new[]
            {
                Contract("A", 1000m, 400m),
                Contract("B", 500m, 500m,
                    Client360ContractStatus.Completed),
                Contract("C", 900m, 0m,
                    Client360ContractStatus.Draft),
                Contract("D", 700m, 100m,
                    Client360ContractStatus.Cancelled),
                Contract("E", 300m, 100m,
                    Client360ContractStatus.Suspended)
            }), Options());

            Assert.Equal(5, profile.Contracts.TotalCount);
            var money = Assert.Single(profile.Contracts.MoneyByCurrency);
            Assert.Equal("EGP", money.Currency);
            Assert.Equal(1800m, money.TotalAmount);
            Assert.Equal(1000m, money.PaidAmount);
            Assert.Equal(800m, money.OutstandingAmount);
            Assert.Equal(0m, money.OverpaidAmount);
            Assert.Equal(3, money.ContractCount);
            Assert.Equal(1, profile.Contracts.CountsByStatus
                .Single(c => c.Status == Client360ContractStatus.Draft)
                .Count);
        }

        [Fact]
        public void Contracts_OverpaidIsCreditAndInfoAlert()
        {
            var profile = Client360Aggregator.Build(Input(contracts: new[]
            {
                Contract("A", 1000m, 1250m)
            }), Options());

            var line = Assert.Single(profile.Contracts.Lines);
            Assert.Equal(0m, line.OutstandingAmount);
            Assert.Equal(250m, line.OverpaidAmount);
            var alert = Assert.Single(profile.Alerts);
            Assert.Equal(Client360AlertKind.ContractOverpaid, alert.Kind);
            Assert.Equal(Client360AlertSeverity.Info, alert.Severity);
            Assert.Equal(250m, alert.Amount);
            Assert.Equal(Client360AttentionLevel.Info,
                profile.AttentionLevel);
        }

        [Fact]
        public void Money_NeverMixesCurrencies_AndNormalizesCodes()
        {
            var profile = Client360Aggregator.Build(Input(
                contracts: new[]
                {
                    Contract("A", 100m, 0m, currency: " egp "),
                    Contract("B", 200m, 50m, currency: "USD"),
                    Contract("C", 300m, 0m, currency: "")
                },
                balances: new[]
                {
                    new Client360BalanceDto
                    {
                        Id = "b1", SignedAmount = -40m, Currency = "EGP"
                    },
                    new Client360BalanceDto
                    {
                        Id = "b2", SignedAmount = 10m, Currency = "SAR"
                    }
                }), Options());

            Assert.Equal(
                new[] { "", "EGP", "USD" },
                profile.Contracts.MoneyByCurrency
                    .Select(m => m.Currency).ToArray());
            var net = profile.Balances.NetPositionByCurrency;
            Assert.Equal(new[] { "", "EGP", "SAR", "USD" },
                net.Select(n => n.Currency).ToArray());
            Assert.Equal(60m, net.Single(n => n.Currency == "EGP")
                .NetAmount);
            Assert.Equal(150m, net.Single(n => n.Currency == "USD")
                .NetAmount);
            Assert.Equal(300m, net.Single(n => n.Currency == "")
                .NetAmount);
            Assert.Equal(10m, net.Single(n => n.Currency == "SAR")
                .NetAmount);
        }

        [Fact]
        public void Balances_SignedDirectionIsExplicit()
        {
            var profile = Client360Aggregator.Build(Input(balances: new[]
            {
                new Client360BalanceDto
                {
                    Id = "1", SignedAmount = 500m, Currency = "EGP"
                },
                new Client360BalanceDto
                {
                    Id = "2", SignedAmount = -200m, Currency = "EGP"
                },
                new Client360BalanceDto
                {
                    Id = "3", SignedAmount = 0m, Currency = "EGP"
                }
            }), Options());

            var summary = Assert.Single(profile.Balances.ByCurrency);
            Assert.Equal(500m, summary.ReceivableAmount);
            Assert.Equal(200m, summary.CreditAmount);
            Assert.Equal(300m, summary.NetAmount);
            Assert.Equal(3, summary.LineCount);
        }

        [Fact]
        public void NetPosition_SubtractsContractOverpayment()
        {
            var profile = Client360Aggregator.Build(Input(
                contracts: new[] { Contract("A", 100m, 160m) },
                balances: new[]
                {
                    new Client360BalanceDto
                    {
                        Id = "1", SignedAmount = 10m, Currency = "EGP"
                    }
                }), Options());

            var net = Assert.Single(
                profile.Balances.NetPositionByCurrency);
            Assert.Equal(0m, net.ContractOutstandingAmount);
            Assert.Equal(60m, net.ContractOverpaidAmount);
            Assert.Equal(-50m, net.NetAmount);
        }

        [Fact]
        public void InactiveClientWithOutstanding_WarnsPerCurrency()
        {
            var profile = Client360Aggregator.Build(Input(
                active: false,
                contracts: new[]
                {
                    Contract("A", 100m, 0m),
                    Contract("B", 50m, 0m, currency: "USD"),
                    Contract("C", 10m, 10m)
                }), Options());

            var alerts = profile.Alerts.Where(a => a.Kind
                == Client360AlertKind.InactiveClientWithOutstanding)
                .ToList();
            Assert.Equal(2, alerts.Count);
            Assert.All(alerts, a => Assert.Equal(
                Client360AlertSeverity.Warning, a.Severity));
        }

        [Fact]
        public void Licenses_ExpiredAndExpiringAlert_CancelledIgnored()
        {
            var profile = Client360Aggregator.Build(Input(licenses: new[]
            {
                new Client360LicenseDto
                {
                    Id = "L1", Title = "منتهية",
                    Status = Client360LicenseStatus.Issued,
                    IssueDate = AsOf.AddYears(-1),
                    ExpiryDate = AsOf.AddDays(-5)
                },
                new Client360LicenseDto
                {
                    Id = "L2", Title = "قريبة",
                    Status = Client360LicenseStatus.Issued,
                    ExpiryDate = AsOf.AddDays(60)
                },
                new Client360LicenseDto
                {
                    Id = "L3", Title = "بعيدة",
                    Status = Client360LicenseStatus.Issued,
                    ExpiryDate = AsOf.AddDays(61)
                },
                new Client360LicenseDto
                {
                    Id = "L4", Title = "ملغية منتهية",
                    Status = Client360LicenseStatus.Cancelled,
                    ExpiryDate = AsOf.AddDays(-90)
                },
                new Client360LicenseDto
                {
                    Id = "L5", Title = "منتهية بلا تاريخ",
                    Status = Client360LicenseStatus.Expired
                }
            }), Options());

            Assert.Equal(2, profile.Licenses.ExpiredCount);
            Assert.Equal(1, profile.Licenses.ExpiringSoonCount);
            Assert.Equal(AsOf.AddDays(60),
                profile.Licenses.NearestExpiryDate);
            Assert.Equal(Client360AttentionLevel.Critical,
                profile.AttentionLevel);
            Assert.Equal(2, profile.Alerts.Count(a => a.Kind
                == Client360AlertKind.LicenseExpired));
            var soon = Assert.Single(profile.Alerts, a => a.Kind
                == Client360AlertKind.LicenseExpiringSoon);
            Assert.Equal(60, soon.DaysDelta);
            Assert.DoesNotContain(profile.Alerts,
                a => a.RelatedId == "L4");
        }

        [Fact]
        public void Projects_AverageSkipsUnknownAndCancelled()
        {
            var profile = Client360Aggregator.Build(Input(projects: new[]
            {
                new Client360ProjectDto
                {
                    Id = "P1", Name = "جارٍ",
                    Status = Client360ProjectStatus.InProgress,
                    ProgressPercent = 40m
                },
                new Client360ProjectDto
                {
                    Id = "P2", Name = "مكتمل بلا نسبة",
                    Status = Client360ProjectStatus.Completed
                },
                new Client360ProjectDto
                {
                    Id = "P3", Name = "جارٍ بلا نسبة",
                    Status = Client360ProjectStatus.InProgress
                },
                new Client360ProjectDto
                {
                    Id = "P4", Name = "ملغي",
                    Status = Client360ProjectStatus.Cancelled,
                    ProgressPercent = 10m
                }
            }), Options());

            Assert.Equal(2, profile.Projects.ProgressSampleCount);
            Assert.Equal(70m, profile.Projects.AverageProgressPercent);
            Assert.Null(profile.Projects.Lines
                .Single(l => l.Project.Id == "P3")
                .EffectiveProgressPercent);
            Assert.Null(profile.Projects.Lines
                .Single(l => l.Project.Id == "P4")
                .EffectiveProgressPercent);
        }

        [Fact]
        public void Projects_OverdueOnlyWhenStillOpen()
        {
            var profile = Client360Aggregator.Build(Input(projects: new[]
            {
                new Client360ProjectDto
                {
                    Id = "P1", Name = "متأخر",
                    Status = Client360ProjectStatus.InProgress,
                    ExpectedEndDate = AsOf.AddDays(-10)
                },
                new Client360ProjectDto
                {
                    Id = "P2", Name = "مكتمل متأخرًا",
                    Status = Client360ProjectStatus.Completed,
                    ExpectedEndDate = AsOf.AddDays(-10),
                    ActualEndDate = AsOf.AddDays(-2)
                },
                new Client360ProjectDto
                {
                    Id = "P3", Name = "متوقف",
                    Status = Client360ProjectStatus.OnHold,
                    ExpectedEndDate = AsOf.AddDays(-10)
                }
            }), Options());

            Assert.Equal(1, profile.Projects.OverdueCount);
            var alert = Assert.Single(profile.Alerts);
            Assert.Equal(Client360AlertKind.ProjectOverdue, alert.Kind);
            Assert.Equal(-10, alert.DaysDelta);
            Assert.Equal("P1", profile.Projects.Lines[0].Project.Id);
        }

        [Fact]
        public void Activities_SortedRecentLimitedAndCountedByKind()
        {
            var activities = Enumerable.Range(1, 5)
                .Select(i => new Client360ActivityDto
                {
                    Id = "A" + i,
                    OccurredAt = AsOf.AddDays(-i),
                    Kind = i % 2 == 0 ? "دفع" : "مكالمة",
                    Title = "نشاط " + i
                }).ToList();
            activities.Add(new Client360ActivityDto
            {
                Id = "A0", OccurredAt = AsOf, Kind = " ",
                Title = "الأحدث"
            });

            var profile = Client360Aggregator.Build(
                Input(activities: activities), Options(recent: 3));

            Assert.Equal(6, profile.Activities.TotalCount);
            Assert.Equal(AsOf, profile.Activities.LastActivityAt);
            Assert.Equal(new[] { "A0", "A1", "A2" },
                profile.Activities.Recent.Select(a => a.Id).ToArray());
            Assert.Equal(3, profile.Activities.CountsByKind
                .Single(c => c.Kind == "مكالمة").Count);
            Assert.Equal(1, profile.Activities.CountsByKind
                .Single(c => c.Kind == "(بدون نوع)").Count);
        }

        [Fact]
        public void Documents_ArchivedAndDatelessDoNotAlert()
        {
            var profile = Client360Aggregator.Build(Input(documents: new[]
            {
                new Client360DocumentDto
                {
                    Id = "D1", Title = "منتهٍ",
                    ExpiryDate = AsOf.AddDays(-1)
                },
                new Client360DocumentDto
                {
                    Id = "D2", Title = "قريب",
                    ExpiryDate = AsOf.AddDays(30)
                },
                new Client360DocumentDto
                {
                    Id = "D3", Title = "مؤرشف منتهٍ",
                    ExpiryDate = AsOf.AddDays(-100),
                    IsArchived = true
                },
                new Client360DocumentDto
                {
                    Id = "D4", Title = "بلا تاريخ"
                }
            }), Options());

            Assert.Equal(4, profile.Documents.TotalCount);
            Assert.Equal(1, profile.Documents.ArchivedCount);
            Assert.Equal(1, profile.Documents.ExpiredCount);
            Assert.Equal(1, profile.Documents.ExpiringSoonCount);
            Assert.Equal(1, profile.Documents.NoExpiryDateCount);
            Assert.Equal(2, profile.Alerts.Count);
            Assert.Equal("D3",
                profile.Documents.Lines[^1].Document.Id);
        }

        [Fact]
        public void Dues_OverdueSoonUpcomingAndSettled()
        {
            var profile = Client360Aggregator.Build(Input(dues: new[]
            {
                new Client360DueItemDto
                {
                    Id = "U1", Title = "متأخر جزئي",
                    DueDate = AsOf.AddDays(-3),
                    Amount = 1000m, PaidAmount = 250m,
                    Currency = "EGP"
                },
                new Client360DueItemDto
                {
                    Id = "U2", Title = "اليوم",
                    DueDate = AsOf, Amount = 500m, Currency = "EGP"
                },
                new Client360DueItemDto
                {
                    Id = "U3", Title = "بعد أسبوع",
                    DueDate = AsOf.AddDays(7),
                    Amount = 300m, Currency = "EGP"
                },
                new Client360DueItemDto
                {
                    Id = "U4", Title = "بعيد",
                    DueDate = AsOf.AddDays(8),
                    Amount = 200m, Currency = "EGP"
                },
                new Client360DueItemDto
                {
                    Id = "U5", Title = "مسدد",
                    DueDate = AsOf.AddDays(-30),
                    Amount = 900m, PaidAmount = 900m,
                    Currency = "EGP"
                },
                new Client360DueItemDto
                {
                    Id = "U6", Title = "ملغي",
                    DueDate = AsOf.AddDays(-30),
                    Amount = 900m, IsCancelled = true,
                    Currency = "EGP"
                }
            }), Options());

            Assert.Equal(6, profile.Dues.TotalCount);
            Assert.Equal(4, profile.Dues.OpenCount);
            Assert.Equal(1, profile.Dues.OverdueCount);
            Assert.Equal(2, profile.Dues.DueSoonCount);
            Assert.Equal(AsOf.AddDays(-3), profile.Dues.NextDueDate);
            var money = Assert.Single(profile.Dues.MoneyByCurrency);
            Assert.Equal(750m, money.OverdueAmount);
            Assert.Equal(800m, money.DueSoonAmount);
            Assert.Equal(200m, money.UpcomingAmount);
            Assert.Equal(1750m, money.TotalOpenAmount);

            var overdue = Assert.Single(profile.Alerts, a => a.Kind
                == Client360AlertKind.OverdueDue);
            Assert.Equal(Client360AlertSeverity.Critical,
                overdue.Severity);
            Assert.Equal(750m, overdue.Amount);
            Assert.Equal(-3, overdue.DaysDelta);
            Assert.Equal(2, profile.Alerts.Count(a => a.Kind
                == Client360AlertKind.DueSoon));
        }

        [Fact]
        public void Alerts_SortedBySeverityThenDate()
        {
            var profile = Client360Aggregator.Build(Input(
                documents: new[]
                {
                    new Client360DocumentDto
                    {
                        Id = "D1", Title = "قريب",
                        ExpiryDate = AsOf.AddDays(2)
                    }
                },
                dues: new[]
                {
                    new Client360DueItemDto
                    {
                        Id = "U1", Title = "متأخر أحدث",
                        DueDate = AsOf.AddDays(-1), Amount = 10m
                    },
                    new Client360DueItemDto
                    {
                        Id = "U2", Title = "متأخر أقدم",
                        DueDate = AsOf.AddDays(-9), Amount = 10m
                    },
                    new Client360DueItemDto
                    {
                        Id = "U3", Title = "قريب",
                        DueDate = AsOf.AddDays(1), Amount = 10m
                    }
                }), Options());

            Assert.Equal(new[] { "U2", "U1", "U3", "D1" },
                profile.Alerts.Select(a => a.RelatedId).ToArray());
        }

        [Fact]
        public void DataIssues_AreReportedAndValuesNormalized()
        {
            var profile = Client360Aggregator.Build(Input(
                contracts: new[]
                {
                    new Client360ContractDto
                    {
                        Id = "", Title = "عقد شاذ",
                        TotalAmount = -100m, PaidAmount = -5m,
                        StartDate = AsOf, EndDate = AsOf.AddDays(-1)
                    }
                },
                licenses: new[]
                {
                    new Client360LicenseDto
                    {
                        Id = "L1", Title = "ترخيص شاذ",
                        Status = Client360LicenseStatus.Issued,
                        IssueDate = AsOf,
                        ExpiryDate = AsOf.AddDays(-1)
                    }
                },
                projects: new[]
                {
                    new Client360ProjectDto
                    {
                        Id = "P1", Name = "مشروع شاذ",
                        ProgressPercent = 140m
                    }
                },
                activities: new[]
                {
                    new Client360ActivityDto
                    {
                        Id = "A1", OccurredAt = AsOf.AddDays(3),
                        Title = "مستقبلي"
                    }
                },
                dues: new[]
                {
                    new Client360DueItemDto
                    {
                        Id = "U1", Title = "مستحق شاذ",
                        DueDate = AsOf.AddDays(-1),
                        Amount = -50m, PaidAmount = -1m
                    }
                }), Options());

            var kinds = profile.DataIssues.Select(i => i.Kind).ToList();
            Assert.Contains(Client360DataIssueKind.MissingIdentifier,
                kinds);
            Assert.Contains(Client360DataIssueKind.NegativeAmount, kinds);
            Assert.Contains(Client360DataIssueKind.EndBeforeStart, kinds);
            Assert.Contains(Client360DataIssueKind.ExpiryBeforeIssue,
                kinds);
            Assert.Contains(Client360DataIssueKind.ProgressOutOfRange,
                kinds);
            Assert.Contains(Client360DataIssueKind.FutureActivity, kinds);
            // السالب عومل صفرًا: لا مستحق مفتوح ولا باقي عقد سالب.
            Assert.Equal(0, profile.Dues.OpenCount);
            Assert.Equal(0m, Assert.Single(
                profile.Contracts.MoneyByCurrency).OutstandingAmount);
            Assert.Equal(100m, profile.Projects.Lines[0]
                .EffectiveProgressPercent);
        }

        [Fact]
        public void Options_AreClampedNotFatal()
        {
            var profile = Client360Aggregator.Build(Input(
                activities: new[]
                {
                    new Client360ActivityDto
                    {
                        Id = "A1", OccurredAt = AsOf, Title = "نشاط"
                    }
                },
                dues: new[]
                {
                    new Client360DueItemDto
                    {
                        Id = "U1", Title = "غدًا",
                        DueDate = AsOf.AddDays(1), Amount = 10m
                    }
                }), Options(dueSoon: -5, licenseWarn: -1,
                    documentWarn: -1, recent: -3));

            // حدّ قريب = 0 بعد التقييد: مستحق الغد ليس قريبًا.
            Assert.Equal(0, profile.Dues.DueSoonCount);
            Assert.Empty(profile.Activities.Recent);
            Assert.Equal(1, profile.Activities.TotalCount);
        }

        [Fact]
        public void Build_IsDeterministicAndDoesNotMutateInput()
        {
            var contracts = new List<Client360ContractDto>
            {
                Contract("B", 200m, 50m),
                Contract("A", 100m, 0m)
            };
            var input = Input(contracts: contracts);

            var first = Client360Aggregator.Build(input, Options());
            var second = Client360Aggregator.Build(input, Options());

            Assert.Equal(
                first.Contracts.Lines.Select(l => l.Contract.Id),
                second.Contracts.Lines.Select(l => l.Contract.Id));
            Assert.Equal(new[] { "B", "A" },
                contracts.Select(c => c.Id).ToArray());
            // الأكبر باقيًا أولًا.
            Assert.Equal("B", first.Contracts.Lines[0].Contract.Id);
        }

        [Fact]
        public void Money_RoundsToTwoDecimalsAwayFromZero()
        {
            var profile = Client360Aggregator.Build(Input(
                contracts: new[] { Contract("A", 100.005m, 0m) }),
                Options());

            Assert.Equal(100.01m, Assert.Single(
                profile.Contracts.MoneyByCurrency).OutstandingAmount);
        }
    }
}
