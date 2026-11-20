using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace SignBridge.Api.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialSemanticPivot : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "concept_nodes",
                columns: table => new
                {
                    concept_id = table.Column<string>(type: "text", nullable: false),
                    semantic_label_pt_br = table.Column<string>(type: "text", nullable: false),
                    semantic_label_en_us = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    is_directional_verb = table.Column<bool>(type: "boolean", nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_concept_nodes", x => x.concept_id);
                });

            migrationBuilder.CreateTable(
                name: "false_cognates",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    source_language = table.Column<string>(type: "text", nullable: false),
                    target_language = table.Column<string>(type: "text", nullable: false),
                    symbol = table.Column<string>(type: "text", nullable: false),
                    category = table.Column<string>(type: "text", nullable: false),
                    warning_note = table.Column<string>(type: "text", nullable: false),
                    source_reference = table.Column<string>(type: "text", nullable: false),
                    validation_status = table.Column<string>(type: "text", nullable: false),
                    verified_by_deaf_reviewer = table.Column<bool>(type: "boolean", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_false_cognates", x => x.id);
                    table.CheckConstraint("ck_false_cognates_validation_status", "validation_status IN ('PENDENTE_VALIDACAO', 'VALIDADO')");
                });

            migrationBuilder.CreateTable(
                name: "fingerspelling_maps",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    source_language = table.Column<string>(type: "text", nullable: false),
                    target_language = table.Column<string>(type: "text", nullable: false),
                    letter = table.Column<string>(type: "text", nullable: false),
                    target_pose_key = table.Column<string>(type: "text", nullable: false),
                    animation_clip_url = table.Column<string>(type: "text", nullable: true),
                    source_reference = table.Column<string>(type: "text", nullable: false),
                    validation_status = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fingerspelling_maps", x => x.id);
                    table.CheckConstraint("ck_fingerspelling_maps_validation_status", "validation_status IN ('PENDENTE_VALIDACAO', 'VALIDADO')");
                });

            migrationBuilder.CreateTable(
                name: "sign_variants",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityAlwaysColumn),
                    concept_id = table.Column<string>(type: "text", nullable: false),
                    language_code = table.Column<string>(type: "text", nullable: false),
                    region_code = table.Column<string>(type: "text", nullable: false),
                    gloss = table.Column<string>(type: "text", nullable: false),
                    animation_clip_url = table.Column<string>(type: "text", nullable: true),
                    source_reference = table.Column<string>(type: "text", nullable: false),
                    validation_status = table.Column<string>(type: "text", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "timestamptz", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_sign_variants", x => x.id);
                    table.CheckConstraint("ck_sign_variants_validation_status", "validation_status IN ('PENDENTE_VALIDACAO', 'VALIDADO')");
                    table.ForeignKey(
                        name: "FK_sign_variants_concept_nodes_concept_id",
                        column: x => x.concept_id,
                        principalTable: "concept_nodes",
                        principalColumn: "concept_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "concept_nodes",
                columns: new[] { "concept_id", "category", "created_at_utc", "is_directional_verb", "semantic_label_en_us", "semantic_label_pt_br" },
                values: new object[,]
                {
                    { "ADJ_BAD", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Bad", "Ruim" },
                    { "COURTESY_PLEASE", "Courtesy", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Please", "Por favor" },
                    { "COURTESY_SORRY", "Courtesy", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Sorry", "Desculpa" },
                    { "COURTESY_THANK_YOU", "Courtesy", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Thank you", "Obrigado(a)" },
                    { "GREETING_HELLO", "Greeting", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Hello / Hi", "Olá / Oi" },
                    { "NOUN_APPLE", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Apple", "Maçã" },
                    { "NOUN_BATHROOM", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Bathroom", "Banheiro" },
                    { "NOUN_CHEST", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Chest", "Tórax / Peito" },
                    { "NOUN_DOCTOR", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Doctor", "Médico(a)" },
                    { "NOUN_FAMILY", "EverydayRegional", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Family", "Família" },
                    { "NOUN_FEAR", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Fear", "Medo" },
                    { "NOUN_HEAD", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Head", "Cabeça" },
                    { "NOUN_HOME", "EverydayRegional", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Home", "Casa" },
                    { "NOUN_HOSPITAL", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Hospital", "Hospital" },
                    { "NOUN_MEDICINE", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Medicine", "Remédio" },
                    { "NOUN_NOISE", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Noise", "Barulho" },
                    { "NOUN_STOMACH", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Stomach", "Abdômen / Barriga" },
                    { "NOUN_STUDENT", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Student", "Aluno" },
                    { "NOUN_VACCINE", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Vaccine", "Vacina" },
                    { "NOUN_WATER", "CorePhrase", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Water", "Água" },
                    { "NOUN_WILL", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Will / Desire", "Vontade" },
                    { "NOUN_WORK", "EverydayRegional", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Work", "Trabalho" },
                    { "NUM_FIVE", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Five", "Cinco" },
                    { "PRONOUN_I", "CorePhrase", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "I / Me", "Eu" },
                    { "PRONOUN_YOU", "CorePhrase", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "You", "Você" },
                    { "RESPONSE_NO", "Courtesy", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "No", "Não" },
                    { "RESPONSE_YES", "Courtesy", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Yes", "Sim" },
                    { "STATUS_BETTER", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Better", "Melhor" },
                    { "STATUS_WORSE", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Worse", "Pior" },
                    { "SYMPTOM_PAIN", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Pain", "Dor" },
                    { "URGENCY_EMERGENCY", "MedicalTriage", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Emergency", "Emergência" },
                    { "VERB_ASK", "DirectionalVerb", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Ask", "Perguntar" },
                    { "VERB_GIVE", "DirectionalVerb", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Give", "Dar" },
                    { "VERB_HELP", "DirectionalVerb", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Help", "Ajudar" },
                    { "VERB_KNOW", "MindsLibras", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Know", "Conhecer" },
                    { "VERB_NEED", "CorePhrase", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Need", "Precisar" },
                    { "VERB_TELL", "DirectionalVerb", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), true, "Tell", "Avisar / Dizer" },
                    { "VERB_UNDERSTAND", "CorePhrase", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Understand", "Entender" },
                    { "VERB_WAIT", "CorePhrase", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Wait", "Esperar" },
                    { "VERB_WANT", "CorePhrase", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), false, "Want", "Querer" }
                });

            migrationBuilder.InsertData(
                table: "fingerspelling_maps",
                columns: new[] { "id", "animation_clip_url", "letter", "source_language", "source_reference", "target_language", "target_pose_key", "updated_at_utc", "validation_status" },
                values: new object[,]
                {
                    { 1L, null, "A", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_a", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 2L, null, "B", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_b", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 3L, null, "C", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_c", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 4L, null, "D", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_d", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 5L, null, "E", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_e", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 6L, null, "F", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_f", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 7L, null, "G", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_g", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 8L, null, "H", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_h", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 9L, null, "I", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_i", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 10L, null, "J", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_j", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 11L, null, "K", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_k", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 12L, null, "L", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_l", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 13L, null, "M", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_m", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 14L, null, "N", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_n", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 15L, null, "O", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_o", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 16L, null, "P", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_p", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 17L, null, "Q", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_q", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 18L, null, "R", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_r", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 19L, null, "S", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_s", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 20L, null, "T", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_t", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 21L, null, "U", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_u", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 22L, null, "V", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_v", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 23L, null, "W", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_w", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 24L, null, "X", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_x", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 25L, null, "Y", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_y", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 26L, null, "Z", "LIBRAS", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "ASL", "asl_letter_z", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 27L, null, "A", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_a", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 28L, null, "B", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_b", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 29L, null, "C", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_c", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 30L, null, "D", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_d", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 31L, null, "E", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_e", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 32L, null, "F", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_f", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 33L, null, "G", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_g", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 34L, null, "H", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_h", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 35L, null, "I", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_i", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 36L, null, "J", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_j", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 37L, null, "K", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_k", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 38L, null, "L", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_l", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 39L, null, "M", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_m", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 40L, null, "N", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_n", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 41L, null, "O", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_o", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 42L, null, "P", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_p", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 43L, null, "Q", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_q", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 44L, null, "R", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_r", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 45L, null, "S", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_s", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 46L, null, "T", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_t", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 47L, null, "U", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_u", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 48L, null, "V", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_v", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 49L, null, "W", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_w", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 50L, null, "X", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_x", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 51L, null, "Y", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_y", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 52L, null, "Z", "ASL", "Mapeamento A–Z base aguardando fonte lexicográfica publicada e revisão surda", "LIBRAS", "libras_letter_z", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" }
                });

            migrationBuilder.InsertData(
                table: "sign_variants",
                columns: new[] { "id", "animation_clip_url", "concept_id", "gloss", "language_code", "region_code", "source_reference", "updated_at_utc", "validation_status" },
                values: new object[,]
                {
                    { 1L, null, "GREETING_HELLO", "OLA", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 2L, null, "COURTESY_THANK_YOU", "OBRIGADO", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 3L, null, "COURTESY_PLEASE", "POR_FAVOR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 4L, null, "COURTESY_SORRY", "DESCULPA", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 5L, null, "RESPONSE_YES", "SIM", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 6L, null, "RESPONSE_NO", "NAO", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 7L, null, "PRONOUN_I", "EU", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 8L, null, "PRONOUN_YOU", "VOCE", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 9L, null, "VERB_WANT", "QUERER", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 10L, null, "NOUN_WATER", "AGUA", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 11L, null, "VERB_NEED", "PRECISAR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 12L, null, "VERB_UNDERSTAND", "ENTENDER", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 13L, null, "VERB_WAIT", "ESPERAR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 14L, null, "VERB_HELP", "AJUDAR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 15L, null, "VERB_GIVE", "DAR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 16L, null, "VERB_ASK", "PERGUNTAR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 17L, null, "VERB_TELL", "AVISAR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 18L, null, "SYMPTOM_PAIN", "DOR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 19L, null, "NOUN_HEAD", "CABECA", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 20L, null, "NOUN_CHEST", "TORAX", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 21L, null, "NOUN_STOMACH", "ABDOMEN", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 22L, null, "NOUN_DOCTOR", "MEDICO", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 23L, null, "NOUN_HOSPITAL", "HOSPITAL", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 24L, null, "NOUN_MEDICINE", "REMEDIO", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 25L, null, "URGENCY_EMERGENCY", "EMERGENCIA", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 26L, null, "STATUS_BETTER", "MELHOR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 27L, null, "STATUS_WORSE", "PIOR", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 28L, null, "NOUN_BATHROOM", "BANHEIRO", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 29L, null, "NOUN_FEAR", "MEDO", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 30L, null, "ADJ_BAD", "RUIM", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 31L, null, "NOUN_VACCINE", "VACINA", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 32L, null, "NOUN_WILL", "VONTADE", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 33L, null, "NOUN_STUDENT", "ALUNO", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 34L, null, "VERB_KNOW", "CONHECER", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 35L, null, "NOUN_APPLE", "MACA", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 36L, null, "NUM_FIVE", "CINCO", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 37L, null, "NOUN_NOISE", "BARULHO", "LIBRAS", "BR", "MINDS-Libras (Zenodo 2667329, CC BY 4.0) — glosa/ASL aguardando validação humana", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 38L, null, "NOUN_HOME", "CASA", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 39L, null, "NOUN_FAMILY", "FAMILIA", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 40L, null, "NOUN_WORK", "TRABALHO", "LIBRAS", "BR", "Vocabulário fechado MVP (Spike D) — aguardando consulta SignBank UFSC e revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 41L, null, "GREETING_HELLO", "HELLO", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 42L, null, "COURTESY_THANK_YOU", "THANK_YOU", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 43L, null, "COURTESY_PLEASE", "PLEASE", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 44L, null, "COURTESY_SORRY", "SORRY", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 45L, null, "RESPONSE_YES", "YES", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 46L, null, "RESPONSE_NO", "NO", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 47L, null, "PRONOUN_I", "ME", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 48L, null, "PRONOUN_YOU", "YOU", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 49L, null, "VERB_WANT", "WANT", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 50L, null, "NOUN_WATER", "WATER", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 51L, null, "VERB_NEED", "NEED", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 52L, null, "VERB_UNDERSTAND", "UNDERSTAND", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 53L, null, "VERB_WAIT", "WAIT", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 54L, null, "VERB_HELP", "HELP", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 55L, null, "VERB_GIVE", "GIVE", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 56L, null, "VERB_ASK", "ASK", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 57L, null, "VERB_TELL", "TELL", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 58L, null, "SYMPTOM_PAIN", "PAIN", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 59L, null, "NOUN_HEAD", "HEAD", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 60L, null, "NOUN_CHEST", "CHEST", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 61L, null, "NOUN_STOMACH", "STOMACH", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 62L, null, "NOUN_DOCTOR", "DOCTOR", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 63L, null, "NOUN_HOSPITAL", "HOSPITAL", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 64L, null, "NOUN_MEDICINE", "MEDICINE", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 65L, null, "URGENCY_EMERGENCY", "EMERGENCY", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 66L, null, "STATUS_BETTER", "BETTER", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 67L, null, "STATUS_WORSE", "WORSE", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 68L, null, "NOUN_BATHROOM", "BATHROOM", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 69L, null, "NOUN_FEAR", "FEAR", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 70L, null, "ADJ_BAD", "BAD", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 71L, null, "NOUN_VACCINE", "VACCINE", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 72L, null, "NOUN_WILL", "WILL", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 73L, null, "NOUN_STUDENT", "STUDENT", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 74L, null, "VERB_KNOW", "KNOW", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 75L, null, "NOUN_APPLE", "APPLE", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 76L, null, "NUM_FIVE", "FIVE", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 77L, null, "NOUN_NOISE", "NOISE", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 78L, null, "NOUN_HOME", "HOME", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 79L, null, "NOUN_FAMILY", "FAMILY", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 80L, null, "NOUN_WORK", "WORK", "ASL", "US", "Rótulo provisório para alinhamento ASL Citizen / revisão surda", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 81L, null, "NOUN_HOME", "CASA", "LIBRAS", "BA", "Candidato regional (Spike D §2.6) — sem variação inventada; aguardando SignBank UFSC e revisor surdo", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 82L, null, "NOUN_FAMILY", "FAMILIA", "LIBRAS", "BA", "Candidato regional (Spike D §2.6) — sem variação inventada; aguardando SignBank UFSC e revisor surdo", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 83L, null, "NOUN_WORK", "TRABALHO", "LIBRAS", "BA", "Candidato regional (Spike D §2.6) — sem variação inventada; aguardando SignBank UFSC e revisor surdo", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 84L, null, "NOUN_HOME", "CASA", "LIBRAS", "SP", "Candidato regional (Spike D §2.6) — sem variação inventada; aguardando SignBank UFSC e revisor surdo", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 85L, null, "NOUN_FAMILY", "FAMILIA", "LIBRAS", "SP", "Candidato regional (Spike D §2.6) — sem variação inventada; aguardando SignBank UFSC e revisor surdo", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" },
                    { 86L, null, "NOUN_WORK", "TRABALHO", "LIBRAS", "SP", "Candidato regional (Spike D §2.6) — sem variação inventada; aguardando SignBank UFSC e revisor surdo", new DateTimeOffset(new DateTime(2026, 11, 19, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)), "PENDENTE_VALIDACAO" }
                });

            migrationBuilder.CreateIndex(
                name: "ux_false_cognates_direction_symbol",
                table: "false_cognates",
                columns: new[] { "source_language", "target_language", "symbol" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ux_fingerspelling_maps_direction_letter",
                table: "fingerspelling_maps",
                columns: new[] { "source_language", "target_language", "letter" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sign_variants_concept_id",
                table: "sign_variants",
                column: "concept_id");

            migrationBuilder.CreateIndex(
                name: "ix_sign_variants_locale_gloss",
                table: "sign_variants",
                columns: new[] { "language_code", "region_code", "gloss" });

            migrationBuilder.CreateIndex(
                name: "ux_sign_variants_concept_locale",
                table: "sign_variants",
                columns: new[] { "concept_id", "language_code", "region_code" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "false_cognates");

            migrationBuilder.DropTable(
                name: "fingerspelling_maps");

            migrationBuilder.DropTable(
                name: "sign_variants");

            migrationBuilder.DropTable(
                name: "concept_nodes");
        }
    }
}
