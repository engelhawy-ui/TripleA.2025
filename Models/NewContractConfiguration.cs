using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SimpleAccountingAppNew.Models;

namespace SimpleAccountingAppNew.Models
{
    public class NewContractConfiguration : IEntityTypeConfiguration<NewContract>
    {
        public void Configure(EntityTypeBuilder<NewContract> builder)
        {
            builder.HasKey(c => c.ID);

            builder.Property(c => c.ContractType)
                .HasConversion<int>()
                .IsRequired();

            builder.Property(c => c.ContractNumber)
                .HasMaxLength(50);

            builder.Property(c => c.OfficeAddress)
                .HasMaxLength(500);

            builder.Property(c => c.TaxCardNumber)
                .HasMaxLength(50);

            builder.Property(c => c.Notes)
                .HasMaxLength(1000);

            builder.HasOne(c => c.Client)
                .WithMany()
                .HasForeignKey(c => c.ClientId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(c => c.Engineer)
                .WithMany()
                .HasForeignKey(c => c.EngineerId)
                .OnDelete(DeleteBehavior.Restrict);

            builder.HasOne(c => c.LandLicenseContract)
                .WithOne(llc => llc.Contract)
                .HasForeignKey<LandLicenseContract>(llc => llc.ContractId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasOne(c => c.SupervisionContract)
                .WithOne(sc => sc.Contract)
                .HasForeignKey<SupervisionContract>(sc => sc.ContractId)
                .OnDelete(DeleteBehavior.Cascade);
        }
    }

    public class LandLicenseContractConfiguration : IEntityTypeConfiguration<LandLicenseContract>
    {
        public void Configure(EntityTypeBuilder<LandLicenseContract> builder)
        {
            builder.HasKey(llc => llc.ID);

            builder.Property(llc => llc.ReceivedDocuments)
                .HasMaxLength(1000);

            builder.Property(llc => llc.AgreementTerms)
                .HasMaxLength(2000);
        }
    }

    public class SupervisionContractConfiguration : IEntityTypeConfiguration<SupervisionContract>
    {
        public void Configure(EntityTypeBuilder<SupervisionContract> builder)
        {
            builder.HasKey(sc => sc.ID);

            builder.Property(sc => sc.FeeType)
                .HasConversion<int>()
                .IsRequired();
        }
    }

    public class SupervisionItemConfiguration : IEntityTypeConfiguration<SupervisionItem>
    {
        public void Configure(EntityTypeBuilder<SupervisionItem> builder)
        {
            builder.HasKey(si => si.ID);

            builder.Property(si => si.ItemName)
                .IsRequired()
                .HasMaxLength(200);

            builder.Property(si => si.ExpectedCost)
                .HasColumnType("decimal(18,2)");

            builder.Property(si => si.FixedFeeAmount)
                .HasColumnType("decimal(18,2)");

            builder.Property(si => si.CalculatedFee)
                .HasColumnType("decimal(18,2)");

            builder.Property(si => si.FeeType)
                .HasConversion<int>()
                .IsRequired();

            builder.HasOne(si => si.SupervisionContract)
                .WithMany(sc => sc.SupervisionItems)
                .HasForeignKey(si => si.SupervisionContractId)
                .OnDelete(DeleteBehavior.Cascade);

            builder.HasIndex(si => new { si.SupervisionContractId, si.Order })
                .IsUnique();
        }
    }
}
