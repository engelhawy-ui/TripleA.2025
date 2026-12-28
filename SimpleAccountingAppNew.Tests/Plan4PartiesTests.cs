using System;
using SimpleAccountingAppNew.Services.Plan4.Parties;
using Xunit;

namespace SimpleAccountingAppNew.Tests
{
    /// <summary>
    /// خطة 4 مسار 2/20: الطرف الموحّد بأدواره السبعة، تطبيع المعرّفات،
    /// كشف التكرار بالهاتف/القومي/الضريبي، وحارس منع دمج طرفين لهما
    /// حركات مالية دون خطة معتمدة. منطق نقي BCL، بيانات اصطناعية فقط.
    /// </summary>
    public class Plan4PartiesTests
    {
        private static UnifiedParty Party(
            string id,
            PartyRole roles = PartyRole.Client,
            string name = "طرف اصطناعي",
            PartyKind kind = PartyKind.Individual) =>
            new(id, name, kind, roles);

        // ---------- الأدوار ----------

        [Fact]
        public void Roles_SevenRolesWithArabicLabels()
        {
            Assert.Equal(7, PartyRoles.All.Count);
            Assert.Equal("عميل", PartyRoles.Label(PartyRole.Client));
            Assert.Equal("مورد", PartyRoles.Label(PartyRole.Supplier));
            Assert.Equal("مقاول", PartyRoles.Label(PartyRole.Contractor));
            Assert.Equal("مقدم خدمة", PartyRoles.Label(PartyRole.ServiceProvider));
            Assert.Equal("مهندس", PartyRoles.Label(PartyRole.Engineer));
            Assert.Equal("شريك", PartyRoles.Label(PartyRole.Partner));
            Assert.Equal("مالك وحدة", PartyRoles.Label(PartyRole.UnitOwner));
        }

        [Fact]
        public void Roles_CombineAddRemoveUnion()
        {
            var roles = PartyRoles.Add(PartyRole.Contractor, PartyRole.UnitOwner);
            Assert.True(roles.HasFlag(PartyRole.Contractor));
            Assert.True(roles.HasFlag(PartyRole.UnitOwner));
            Assert.Equal(2, PartyRoles.Count(roles));
            Assert.Equal(
                new[] { "مقاول", "مالك وحدة" },
                PartyRoles.Labels(roles));

            roles = PartyRoles.Remove(roles, PartyRole.Contractor);
            Assert.Equal(PartyRole.UnitOwner, roles);

            Assert.Equal(
                PartyRole.Client | PartyRole.Supplier | PartyRole.Engineer,
                PartyRoles.Union(
                    PartyRole.Client | PartyRole.Supplier,
                    PartyRole.Supplier | PartyRole.Engineer));
            Assert.True(PartyRoles.HasUnknownBits((PartyRole)(1 << 12)));
            Assert.False(PartyRoles.HasUnknownBits(PartyRoles.KnownMask));
        }

        // ---------- تطبيع المعرّفات ----------

        [Theory]
        [InlineData("01012345678", "01012345678")]
        [InlineData("+20 101 234 5678", "01012345678")]
        [InlineData("00201012345678", "01012345678")]
        [InlineData("201012345678", "01012345678")]
        [InlineData("1012345678", "01012345678")]
        [InlineData("010-1234-5678", "01012345678")]
        [InlineData("٠١٠١٢٣٤٥٦٧٨", "01012345678")]
        public void Phone_NormalizesToLocalForm(string input, string expected)
        {
            Assert.Equal(expected, PartyIdentifiers.NormalizePhone(input));
            Assert.True(PartyIdentifiers.IsValidEgyptianMobile(expected));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("بدون أرقام")]
        public void Phone_EmptyInputIsNull(string? input)
        {
            Assert.Null(PartyIdentifiers.NormalizePhone(input));
        }

        [Theory]
        [InlineData("01312345678")] // بادئة غير مصرية
        [InlineData("0101234567")]  // قصير
        [InlineData("010123456789")] // طويل
        [InlineData("0223456789")]  // أرضي لا محمول
        public void Phone_InvalidMobileRejected(string phone)
        {
            Assert.False(PartyIdentifiers.IsValidEgyptianMobile(phone));
        }

        [Fact]
        public void NationalIdAndTaxNumber_FormatRules()
        {
            Assert.Equal("29001011234567",
                PartyIdentifiers.NormalizeNationalId("2900 1011 2345 67"));
            Assert.True(PartyIdentifiers.IsValidNationalId("29001011234567"));
            Assert.True(PartyIdentifiers.IsValidNationalId("30501011234567"));
            Assert.False(PartyIdentifiers.IsValidNationalId("19001011234567"));
            Assert.False(PartyIdentifiers.IsValidNationalId("2900101123456"));

            Assert.Equal("123456789",
                PartyIdentifiers.NormalizeTaxNumber("123-456-789"));
            Assert.True(PartyIdentifiers.IsValidTaxNumber("123456789"));
            Assert.False(PartyIdentifiers.IsValidTaxNumber("12345678"));
            Assert.Null(PartyIdentifiers.NormalizeTaxNumber("  "));
        }

        [Fact]
        public void PlaceholderAndMask()
        {
            Assert.True(PartyIdentifiers.IsPlaceholder("01000000000"));
            Assert.True(PartyIdentifiers.IsPlaceholder("11111111111"));
            Assert.False(PartyIdentifiers.IsPlaceholder("01012345678"));
            Assert.Equal("290***67", PartyIdentifiers.Mask("29001011234567"));
            Assert.Equal("***", PartyIdentifiers.Mask("123"));
        }

        // ---------- تحقق الطرف ----------

        [Fact]
        public void Validation_RequiresNameAndAtLeastOneRole()
        {
            var result = PartyValidation.Validate(
                Party("P1", PartyRole.None, " "));
            Assert.False(result.IsValid);
            Assert.Contains(result.Errors, e => e.Code == "NoRoles");
            Assert.Contains(result.Errors, e => e.Code == "MissingName");
        }

        [Fact]
        public void Validation_BadIdentifiersAreErrors()
        {
            var party = Party("P1") with
            {
                NationalId = "12345",
                TaxNumber = "999"
            };
            var result = PartyValidation.Validate(party);
            Assert.Contains(result.Errors, e => e.Code == "InvalidNationalId");
            Assert.Contains(result.Errors, e => e.Code == "InvalidTaxNumber");
        }

        [Fact]
        public void Validation_CompanyWarningsAndMergedMustBeInactive()
        {
            var company = Party("P1", PartyRole.Supplier,
                "شركة اصطناعية", PartyKind.Company) with
            {
                NationalId = "29001011234567"
            };
            var result = PartyValidation.Validate(company);
            Assert.True(result.IsValid);
            Assert.Contains(result.Warnings,
                w => w.Code == "CompanyWithNationalId");
            Assert.Contains(result.Warnings,
                w => w.Code == "CompanyWithoutTaxNumber");

            var mergedActive = Party("P2") with { MergedIntoId = "P1" };
            Assert.Contains(PartyValidation.Validate(mergedActive).Errors,
                e => e.Code == "MergedButActive");
        }

        [Fact]
        public void Validation_ValidMultiRolePartyPasses()
        {
            var party = Party("P1",
                PartyRole.Client | PartyRole.UnitOwner) with
            {
                Phones = new[] { "+20 101 234 5678" },
                NationalId = "29001011234567"
            };
            var result = PartyValidation.Validate(party);
            Assert.True(result.IsValid);
            Assert.Empty(result.Warnings);
        }

        // ---------- كشف التكرار ----------

        [Fact]
        public void Duplicates_PhoneAcrossFormatsIsPossibleMatch()
        {
            var a = Party("P1") with { Phones = new[] { "01012345678" } };
            var b = Party("P2", PartyRole.Supplier) with
            {
                Phones = new[] { "+20 101-234-5678" }
            };
            var matches = PartyDuplicateDetection.FindDuplicates(
                new[] { a, b });
            var match = Assert.Single(matches);
            Assert.Equal(PartyDuplicateKind.Phone, match.Kind);
            Assert.Equal(PartyDuplicateStrength.Possible, match.Strength);
            Assert.Equal("010***78", match.MaskedValue);
        }

        [Fact]
        public void Duplicates_NationalIdAndTaxAreStrongMatches()
        {
            var a = Party("P1") with
            {
                NationalId = "29001011234567",
                TaxNumber = "123-456-789"
            };
            var b = Party("P2", PartyRole.Contractor) with
            {
                NationalId = "٢٩٠٠١٠١١٢٣٤٥٦٧",
                TaxNumber = "123456789"
            };
            var matches = PartyDuplicateDetection.FindDuplicates(
                new[] { a, b });
            Assert.Equal(2, matches.Count);
            Assert.All(matches,
                m => Assert.Equal(PartyDuplicateStrength.Strong, m.Strength));
            Assert.Contains(matches,
                m => m.Kind == PartyDuplicateKind.NationalId
                     && m.MaskedValue == "290***67");
            Assert.Contains(matches,
                m => m.Kind == PartyDuplicateKind.TaxNumber);
        }

        [Fact]
        public void Duplicates_PlaceholdersInvalidAndMergedAreIgnored()
        {
            var a = Party("P1") with
            {
                Phones = new[] { "01000000000" },
                NationalId = "12345"
            };
            var b = Party("P2") with
            {
                Phones = new[] { "01000000000" },
                NationalId = "12345"
            };
            var tombstone = Party("P3") with
            {
                Phones = new[] { "01012345678" },
                IsActive = false,
                MergedIntoId = "P1"
            };
            var alive = Party("P4") with
            {
                Phones = new[] { "01012345678" }
            };
            Assert.Empty(PartyDuplicateDetection.FindDuplicates(
                new[] { a, b, tombstone, alive }));
        }

        [Fact]
        public void Duplicates_CheckCandidateBeforeSave()
        {
            var existing = Party("P1") with
            {
                Phones = new[] { "01012345678" }
            };
            var candidate = Party("P9", PartyRole.UnitOwner) with
            {
                Phones = new[] { "00201012345678" }
            };
            var matches = PartyDuplicateDetection.CheckCandidate(
                candidate, new[] { existing });
            var match = Assert.Single(matches);
            Assert.Contains("P9",
                new[] { match.FirstPartyId, match.SecondPartyId });

            // تعديل الطرف نفسه لا يطابق ذاته.
            Assert.Empty(PartyDuplicateDetection.CheckCandidate(
                existing, new[] { existing }));
        }

        // ---------- حارس الدمج ----------

        private static PartyMergePlan Plan(
            string survivorId = "P1",
            string absorbedId = "P2",
            bool acknowledges = true) =>
            new(survivorId, absorbedId,
                "سجلان لشخص واحد", "معتمِد اصطناعي",
                new DateTimeOffset(2026, 12, 27, 12, 0, 0, TimeSpan.Zero),
                new[] { "نسخة احتياطية", "إعادة توجيه الحركات", "مطابقة أرصدة" },
                acknowledges);

        [Fact]
        public void Merge_BothHaveMovementsWithoutPlanIsBlocked()
        {
            var survivor = Party("P1");
            var absorbed = Party("P2", PartyRole.Supplier);
            var assessment = PartyMergeGuard.Evaluate(
                survivor, absorbed,
                new PartyFinancialFootprint("P1", 10, 2, 5000m),
                new PartyFinancialFootprint("P2", 4, 1, -1500m));
            Assert.False(assessment.Allowed);
            Assert.True(assessment.RequiresPlan);
            Assert.Contains(PartyMergeBlocker.BothHaveFinancialMovements,
                assessment.Blockers);

            var result = PartyMergeGuard.ApplyMerge(
                survivor, absorbed,
                new PartyFinancialFootprint("P1", 10, 2, 5000m),
                new PartyFinancialFootprint("P2", 4, 1, -1500m));
            Assert.False(result.Success);
            Assert.Null(result.Survivor);
            Assert.Null(result.Tombstone);
        }

        [Fact]
        public void Merge_BothHaveMovementsWithCompletePlanIsAllowed()
        {
            var survivor = Party("P1") with
            {
                Phones = new[] { "01012345678" }
            };
            var absorbed = Party("P2",
                PartyRole.Supplier | PartyRole.UnitOwner) with
            {
                Phones = new[] { "+201012345678", "01112345678" },
                NationalId = "29001011234567"
            };
            var result = PartyMergeGuard.ApplyMerge(
                survivor, absorbed,
                new PartyFinancialFootprint("P1", 10, 2, 5000m),
                new PartyFinancialFootprint("P2", 4, 1, -1500m),
                Plan());
            Assert.True(result.Success);
            Assert.Equal(
                PartyRole.Client | PartyRole.Supplier | PartyRole.UnitOwner,
                result.Survivor!.Roles);
            // الهاتف المكرر بصيغتين لا يتكرر في الناجي.
            Assert.Equal(2, result.Survivor.Phones.Count);
            Assert.Equal("29001011234567", result.Survivor.NationalId);
            Assert.False(result.Tombstone!.IsActive);
            Assert.Equal("P1", result.Tombstone.MergedIntoId);
        }

        [Fact]
        public void Merge_PlanWithoutAcknowledgementStillBlocked()
        {
            var assessment = PartyMergeGuard.Evaluate(
                Party("P1"), Party("P2"),
                new PartyFinancialFootprint("P1", 3, 0, 0m),
                new PartyFinancialFootprint("P2", 2, 0, 0m),
                Plan(acknowledges: false));
            Assert.False(assessment.Allowed);
            Assert.Contains(PartyMergeBlocker.BothHaveFinancialMovements,
                assessment.Blockers);
        }

        [Fact]
        public void Merge_IncompleteOrForeignPlanIsInvalid()
        {
            var emptySteps = Plan() with { Steps = Array.Empty<string>() };
            var assessment = PartyMergeGuard.Evaluate(
                Party("P1"), Party("P2"),
                PartyFinancialFootprint.Empty("P1"),
                PartyFinancialFootprint.Empty("P2"),
                emptySteps);
            Assert.False(assessment.Allowed);
            Assert.Contains(PartyMergeBlocker.InvalidPlan, assessment.Blockers);

            var foreign = Plan(survivorId: "PX");
            assessment = PartyMergeGuard.Evaluate(
                Party("P1"), Party("P2"),
                PartyFinancialFootprint.Empty("P1"),
                PartyFinancialFootprint.Empty("P2"),
                foreign);
            Assert.Contains(PartyMergeBlocker.InvalidPlan, assessment.Blockers);
        }

        [Fact]
        public void Merge_OneSideMovementsAllowedWithWarnings()
        {
            var survivor = Party("P1");
            var absorbed = Party("P2", PartyRole.Engineer);
            var assessment = PartyMergeGuard.Evaluate(
                survivor, absorbed,
                new PartyFinancialFootprint("P1", 7, 1, 0m),
                PartyFinancialFootprint.Empty("P2"));
            Assert.True(assessment.Allowed);
            Assert.False(assessment.RequiresPlan);
            Assert.Contains(assessment.Warnings,
                w => w.Contains("مهندس"));
        }

        [Fact]
        public void Merge_ConflictingStrongIdentifiersNeedResolution()
        {
            var survivor = Party("P1") with
            {
                NationalId = "29001011234567",
                TaxNumber = "123456789"
            };
            var absorbed = Party("P2") with
            {
                NationalId = "30501011234567",
                TaxNumber = "987654321"
            };
            var blocked = PartyMergeGuard.Evaluate(
                survivor, absorbed,
                PartyFinancialFootprint.Empty("P1"),
                PartyFinancialFootprint.Empty("P2"),
                Plan());
            Assert.False(blocked.Allowed);
            Assert.Contains(PartyMergeBlocker.ConflictingNationalId,
                blocked.Blockers);
            Assert.Contains(PartyMergeBlocker.ConflictingTaxNumber,
                blocked.Blockers);

            // خطة تحسم التعارض بقيمة ثالثة مخترعة لا تكفي.
            var invented = Plan() with
            {
                SurvivingNationalId = "29001019999999",
                SurvivingTaxNumber = "123456789"
            };
            Assert.False(PartyMergeGuard.Evaluate(
                survivor, absorbed,
                PartyFinancialFootprint.Empty("P1"),
                PartyFinancialFootprint.Empty("P2"),
                invented).Allowed);

            var resolved = Plan() with
            {
                SurvivingNationalId = "29001011234567",
                SurvivingTaxNumber = "987-654-321"
            };
            var result = PartyMergeGuard.ApplyMerge(
                survivor, absorbed,
                PartyFinancialFootprint.Empty("P1"),
                PartyFinancialFootprint.Empty("P2"),
                resolved);
            Assert.True(result.Success);
            Assert.Equal("29001011234567", result.Survivor!.NationalId);
            Assert.Equal("987-654-321", result.Survivor.TaxNumber);
        }

        [Fact]
        public void Merge_SamePartyMergedOrInactiveSurvivorBlocked()
        {
            var party = Party("P1");
            Assert.Contains(
                PartyMergeGuard.Evaluate(party, party,
                    PartyFinancialFootprint.Empty("P1"),
                    PartyFinancialFootprint.Empty("P1")).Blockers,
                b => b == PartyMergeBlocker.SameParty);

            var tombstone = Party("P2") with
            {
                IsActive = false,
                MergedIntoId = "P9"
            };
            Assert.Contains(
                PartyMergeGuard.Evaluate(Party("P1"), tombstone,
                    PartyFinancialFootprint.Empty("P1"),
                    PartyFinancialFootprint.Empty("P2")).Blockers,
                b => b == PartyMergeBlocker.AbsorbedAlreadyMerged);
            Assert.Contains(
                PartyMergeGuard.Evaluate(tombstone, Party("P1"),
                    PartyFinancialFootprint.Empty("P2"),
                    PartyFinancialFootprint.Empty("P1")).Blockers,
                b => b == PartyMergeBlocker.SurvivorAlreadyMerged);

            var inactive = Party("P3") with { IsActive = false };
            Assert.Contains(
                PartyMergeGuard.Evaluate(inactive, Party("P1"),
                    PartyFinancialFootprint.Empty("P3"),
                    PartyFinancialFootprint.Empty("P1")).Blockers,
                b => b == PartyMergeBlocker.SurvivorInactive);
        }

        [Fact]
        public void Merge_RequiredStepsCoverBackupRepointAndAudit()
        {
            var steps = PartyMergeGuard.BuildRequiredSteps(
                Party("P1"), Party("P2"),
                new PartyFinancialFootprint("P1", 10, 2, 5000m),
                new PartyFinancialFootprint("P2", 4, 1, -1500m));
            Assert.Contains(steps, s => s.Contains("نسخة احتياطية"));
            Assert.Contains(steps, s => s.Contains("إعادة توجيه حركات"));
            Assert.Contains(steps, s => s.Contains("لا حذف"));
            Assert.Contains(steps, s => s.Contains("قيد تدقيق"));
            Assert.Contains(steps, s => s.Contains("مطابقة رصيد"));
        }
    }
}
