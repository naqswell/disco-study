// Small command-line bridge to Apple's on-device Foundation Models (Apple Intelligence).
//
// Built by scripts/build-apple-ai.sh and placed beside DiscoStudy.Core.dll in
// BepInEx/plugins/DiscoStudy/DiscoStudyAppleAI. The C# plugin starts it once to probe
// availability and once per LLM request, passing a JSON request on stdin and reading a
// JSON response from stdout. Keeping it out of process keeps the plugin free of Swift
// runtime / IL2CPP interop issues and lets older macOS versions fail the launch cleanly.
//
// Protocol:
//   DiscoStudyAppleAI --probe
//     -> {"available":true,"reason":"","model":"apple-intelligence"}
//   DiscoStudyAppleAI   (reads {"kind":"word"|"sentence","system":"...","user":"...","maxTokens":400,"temperature":0.2})
//     -> {"text":"..."} (word/sentence JSON shaped like StudyPrompts) or {"error":"..."}
//
// Structured generation (@Generable) is used instead of asking the small on-device model
// for free-form JSON: it produces valid fields reliably even when the model's prose is terse.

import Darwin
import Foundation
import FoundationModels

private struct Request: Decodable {
    let kind: String?
    let system: String
    let user: String
    let maxTokens: Int?
    let temperature: Double?
}

private struct ProbeResponse: Encodable {
    let available: Bool
    let reason: String
    let model: String
}

private struct TextResponse: Encodable {
    let text: String
}

private struct ErrorResponse: Encodable {
    let error: String
}

@Generable
private struct WordAnswer {
    @Guide(description: "True only when the word or phrase is a proper name or made-up word with no real meaning to learn.")
    var is_name: Bool

    @Guide(description: "In the requested target/explanation language, at most two short sentences: what the word or phrase means in this line first, then its base form.")
    var word_meaning: String

    @Guide(description: "The whole line in the language being learned at the requested learner level, keeping the same meaning and the word or a simple form of it.")
    var rephrase: String

    @Guide(description: "A natural translation of the whole line from the language being learned into the requested target/explanation language.")
    var translation: String
}

@Generable
private struct SentenceChunkAnswer {
    @Guide(description: "Verbatim words copied exactly from the sentence; never add words that are not in the sentence.")
    var text: String

    @Guide(description: "What this part means, in simple words in the language being learned at the requested learner level.")
    var plain: String
}

@Generable
private struct SentenceAnswer {
    @Guide(description: "One or two sentences in the language being learned at the requested learner level saying what the speaker means.")
    var gist: String

    @Guide(description: "Two to four verbatim chunks of the sentence and their plain-English meanings.")
    var chunks: [SentenceChunkAnswer]

    @Guide(description: "One grammar point in simple words in the language being learned at the requested learner level; may be empty.")
    var grammar: String

    @Guide(description: "One line in simple words in the language being learned at the requested learner level: what to notice, naming a reusable everyday phrase if there is one.")
    var notice: String

    @Guide(description: "One line in simple words in the language being learned at the requested learner level describing the tone.")
    var tone: String

    @Guide(description: "A natural translation of the sentence from the language being learned into the requested target/explanation language.")
    var translation: String
}

@Generable
private struct ParagraphCandidateAnswer {
    @Guide(description: "1-based sentence number from the numbered paragraph that is worth a closer look.")
    var index: Int

    @Guide(description: "One short line in the language being learned: why this sentence is worth a closer look.")
    var why: String
}

@Generable
private struct ParagraphAnswer {
    @Guide(description: "One or two sentences in the language being learned at the requested learner level: the main idea of the paragraph.")
    var gist: String

    @Guide(description: "One or two sentences in the language being learned at the requested learner level: who speaks to whom, what they want or what just happened.")
    var situation: String

    @Guide(description: "Two to four verbatim chunks of the paragraph and their plain meanings.")
    var chunks: [SentenceChunkAnswer]

    @Guide(description: "One to three sentence numbers worth a closer look with a short reason each.")
    var candidate_sentences: [ParagraphCandidateAnswer]

    @Guide(description: "One line in the language being learned at the requested learner level: what to notice overall.")
    var notice: String

    @Guide(description: "Natural translations of the numbered sentences into the requested target language, in order, one per sentence.")
    var translation: [String]
}

@Generable
private struct ReplyOptionAnswer {
    @Guide(description: "1-based reply option number from the numbered list.")
    var index: Int

    @Guide(description: "In the language being learned at the requested learner level: what this reply says or commits the player to saying.")
    var plain: String

    @Guide(description: "One or two words in the language being learned describing the tone (e.g. honest, evasive, joking, aggressive).")
    var tone: String
}

@Generable
private struct RepliesAnswer {
    @Guide(description: "Each numbered reply option explained once, with its plain meaning and tone.")
    var options: [ReplyOptionAnswer]

    @Guide(description: "One or two sentences in the language being learned: how the options differ from each other, without recommending one.")
    var difference: String

    @Guide(description: "One line in the language being learned: what to notice about the wording.")
    var notice: String
}

private struct WordResponse: Encodable {
    let is_name: Bool
    let word_meaning: String
    let rephrase: String
    let translation: String
}

private struct ChunkResponse: Encodable {
    let text: String
    let plain: String
}

private struct SentenceResponse: Encodable {
    let gist: String
    let chunks: [ChunkResponse]
    let grammar: String
    let notice: String
    let tone: String
    let translation: String
}

private struct ParagraphCandidateResponse: Encodable {
    let index: Int
    let why: String
}

private struct ParagraphResponse: Encodable {
    let gist: String
    let situation: String
    let chunks: [ChunkResponse]
    let candidates: [ParagraphCandidateResponse]
    let notice: String
    let translations: [String]
}

private struct ReplyOptionResponse: Encodable {
    let index: Int
    let plain: String
    let tone: String
}

private struct RepliesResponse: Encodable {
    let options: [ReplyOptionResponse]
    let difference: String
    let notice: String
}

private func emit<T: Encodable>(_ value: T) {
    let encoder = JSONEncoder()
    encoder.outputFormatting = [.withoutEscapingSlashes]
    if let data = try? encoder.encode(value), let text = String(data: data, encoding: .utf8) {
        print(text)
    }
}

private func unavailableReason(_ availability: SystemLanguageModel.Availability) -> String {
    switch availability {
    case .available:
        return ""
    case .unavailable(let reason):
        switch reason {
        case .deviceNotEligible:
            return "deviceNotEligible"
        case .appleIntelligenceNotEnabled:
            return "appleIntelligenceNotEnabled"
        case .modelNotReady:
            return "modelNotReady"
        default:
            return "unavailable"
        }
    }
}

@main
private struct Main {
    static func main() async {
        let model = SystemLanguageModel.default
        let availability = model.availability

        if CommandLine.arguments.contains("--probe") {
            let available: Bool
            if case .available = availability {
                available = true
            } else {
                available = false
            }
            emit(ProbeResponse(available: available, reason: unavailableReason(availability), model: "apple-intelligence"))
            exit(0)
        }

        guard case .available = availability else {
            emit(ErrorResponse(error: "Apple Intelligence is unavailable: \(unavailableReason(availability))"))
            exit(2)
        }

        let input = FileHandle.standardInput.readDataToEndOfFile()
        let request: Request
        do {
            request = try JSONDecoder().decode(Request.self, from: input)
        } catch {
            emit(ErrorResponse(error: "Invalid request: \(error.localizedDescription)"))
            exit(2)
        }

        do {
            let session = LanguageModelSession(instructions: request.system)
            let options = GenerationOptions(
                temperature: request.temperature ?? 0.2,
                maximumResponseTokens: request.maxTokens ?? 500
            )
            if (request.kind ?? "word") == "sentence" {
                let response = try await session.respond(to: request.user, generating: SentenceAnswer.self, options: options)
                let answer = response.content
                let payload = SentenceResponse(
                    gist: answer.gist,
                    chunks: answer.chunks.map { ChunkResponse(text: $0.text, plain: $0.plain) },
                    grammar: answer.grammar,
                    notice: answer.notice,
                    tone: answer.tone,
                    translation: answer.translation
                )
                emit(TextResponse(text: encodeJSON(payload)))
                exit(0)
            } else if (request.kind ?? "word") == "paragraph" {
                let response = try await session.respond(to: request.user, generating: ParagraphAnswer.self, options: options)
                let answer = response.content
                let payload = ParagraphResponse(
                    gist: answer.gist,
                    situation: answer.situation,
                    chunks: answer.chunks.map { ChunkResponse(text: $0.text, plain: $0.plain) },
                    candidates: answer.candidate_sentences.map { ParagraphCandidateResponse(index: $0.index, why: $0.why) },
                    notice: answer.notice,
                    translations: answer.translation
                )
                emit(TextResponse(text: encodeJSON(payload)))
                exit(0)
            } else if (request.kind ?? "word") == "replies" {
                let response = try await session.respond(to: request.user, generating: RepliesAnswer.self, options: options)
                let answer = response.content
                let payload = RepliesResponse(
                    options: answer.options.map { ReplyOptionResponse(index: $0.index, plain: $0.plain, tone: $0.tone) },
                    difference: answer.difference,
                    notice: answer.notice
                )
                emit(TextResponse(text: encodeJSON(payload)))
                exit(0)
            } else {
                let response = try await session.respond(to: request.user, generating: WordAnswer.self, options: options)
                let answer = response.content
                let payload = WordResponse(
                    is_name: answer.is_name,
                    word_meaning: answer.word_meaning,
                    rephrase: answer.rephrase,
                    translation: answer.translation
                )
                emit(TextResponse(text: encodeJSON(payload)))
                exit(0)
            }
        } catch {
            emit(ErrorResponse(error: "\(error.localizedDescription) (\(String(describing: error)))"))
            exit(1)
        }
    }

    private static func encodeJSON<T: Encodable>(_ value: T) -> String {
        let encoder = JSONEncoder()
        encoder.outputFormatting = [.withoutEscapingSlashes]
        guard let data = try? encoder.encode(value), let text = String(data: data, encoding: .utf8) else {
            return "{}"
        }
        return text
    }
}
