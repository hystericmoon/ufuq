import Foundation

public struct HTTPRequest: Equatable, Sendable {
    public var method: String
    public var path: String
    public var query: [String: String]
    /// Header names are lower-cased.
    public var headers: [String: String]
    public var body: Data

    public init(method: String, path: String, query: [String: String] = [:], headers: [String: String] = [:], body: Data = Data()) {
        self.method = method
        self.path = path
        self.query = query
        self.headers = headers
        self.body = body
    }
}

public enum HTTPParseResult: Equatable, Sendable {
    /// The head is not complete yet; read more bytes.
    case incomplete
    case request(HTTPRequest)
    /// Reject with this status (400, 405, 413 or 431).
    case invalid(status: Int)
}

/// A minimal HTTP/1.1 request parser supporting GET (no body) and POST (optional Content-Length body).
public enum HTTPRequestParser {
    public static let maxHeadBytes = 8 * 1024
    public static let maxBodyBytes = 25 * 1024 * 1024

    public static func parse(_ data: Data) -> HTTPParseResult {
        let terminator = Data("\r\n\r\n".utf8)
        guard let end = data.range(of: terminator) else {
            return data.count > maxHeadBytes ? .invalid(status: 431) : .incomplete
        }
        guard end.lowerBound <= maxHeadBytes else { return .invalid(status: 431) }
        guard let head = String(data: data[data.startIndex..<end.lowerBound], encoding: .utf8) else {
            return .invalid(status: 400)
        }
        let lines = head.components(separatedBy: "\r\n")
        let parts = lines[0].split(separator: " ", omittingEmptySubsequences: false).map(String.init)
        guard parts.count == 3, parts[2].hasPrefix("HTTP/1.") else { return .invalid(status: 400) }
        let method = parts[0]
        guard method == "GET" || method == "POST" else {
            return .invalid(status: method.allSatisfy({ $0.isUppercase }) && !method.isEmpty ? 405 : 400)
        }
        let target = parts[1]
        guard target.hasPrefix("/") else { return .invalid(status: 400) }

        var headers: [String: String] = [:]
        for line in lines.dropFirst() {
            guard let colon = line.firstIndex(of: ":"), colon != line.startIndex else { return .invalid(status: 400) }
            let name = line[line.startIndex..<colon].lowercased()
            let value = line[line.index(after: colon)...].trimmingCharacters(in: .whitespaces)
            headers[name] = value
        }
        if headers["transfer-encoding"] != nil { return .invalid(status: 413) }

        var body = Data()
        if method == "GET" {
            if let length = headers["content-length"], length != "0" { return .invalid(status: 413) }
        } else {
            let contentLength: Int
            if let lengthStr = headers["content-length"] {
                guard let parsed = Int(lengthStr) else { return .invalid(status: 400) }
                guard parsed >= 0, parsed <= maxBodyBytes else { return .invalid(status: 413) }
                contentLength = parsed
            } else {
                contentLength = 0
            }
            let bodyStart = end.upperBound
            let available = data.count - bodyStart
            if available < contentLength {
                return .incomplete
            }
            if contentLength > 0 {
                body = Data(data[bodyStart..<(bodyStart + contentLength)])
            }
        }

        var path = target
        var query: [String: String] = [:]
        if let q = target.firstIndex(of: "?") {
            path = String(target[target.startIndex..<q])
            for pair in target[target.index(after: q)...].split(separator: "&") {
                let kv = pair.split(separator: "=", maxSplits: 1, omittingEmptySubsequences: false)
                let key = String(kv[0]).removingPercentEncoding ?? String(kv[0])
                let value = kv.count > 1 ? (String(kv[1]).removingPercentEncoding ?? String(kv[1])) : ""
                query[key] = value
            }
        }
        return .request(HTTPRequest(method: method, path: path, query: query, headers: headers, body: body))
    }
}

public struct HTTPResponse: Equatable, Sendable {
    public var status: Int
    public var body: Data

    public init(status: Int, body: Data = Data()) {
        self.status = status
        self.body = body
    }

    static func reason(_ status: Int) -> String {
        switch status {
        case 200: return "OK"
        case 400: return "Bad Request"
        case 401: return "Unauthorized"
        case 404: return "Not Found"
        case 405: return "Method Not Allowed"
        case 413: return "Content Too Large"
        case 431: return "Request Header Fields Too Large"
        case 500: return "Internal Server Error"
        default: return "Error"
        }
    }

    /// Wire bytes. Always closes the connection. An empty body (401 and friends) sends no content.
    public func serialized() -> Data {
        var head = "HTTP/1.1 \(status) \(Self.reason(status))\r\n"
        if !body.isEmpty { head += "Content-Type: application/octet-stream\r\n" }
        head += "Content-Length: \(body.count)\r\nCache-Control: no-store\r\nConnection: close\r\n\r\n"
        return Data(head.utf8) + body
    }
}

public enum HTTPResponseParseResult: Equatable, Sendable {
    case incomplete
    case response(HTTPResponse)
    case invalid
}

/// Parses an HTTP/1.1 response from a peer sync server (`Connection: close`, optional `Content-Length`).
public enum HTTPResponseParser {
    public static let maxHeadBytes = 16 * 1024
    public static let maxBodyBytes = 32 * 1024 * 1024

    public static func parse(_ data: Data, streamClosed: Bool = false) -> HTTPResponseParseResult {
        let terminator = Data("\r\n\r\n".utf8)
        guard let end = data.range(of: terminator) else {
            return (data.count > maxHeadBytes || streamClosed) ? .invalid : .incomplete
        }
        guard end.lowerBound <= maxHeadBytes,
              let head = String(data: data[data.startIndex..<end.lowerBound], encoding: .utf8) else {
            return .invalid
        }
        let lines = head.components(separatedBy: "\r\n")
        guard let statusLine = lines.first else { return .invalid }
        let parts = statusLine.split(separator: " ", maxSplits: 2, omittingEmptySubsequences: false)
        guard parts.count >= 2, parts[0].hasPrefix("HTTP/1."), let status = Int(parts[1]) else {
            return .invalid
        }

        var contentLength: Int?
        for line in lines.dropFirst() {
            guard let colon = line.firstIndex(of: ":") else { continue }
            let name = line[line.startIndex..<colon].lowercased()
            let value = line[line.index(after: colon)...].trimmingCharacters(in: .whitespaces)
            if name == "content-length", let len = Int(value) {
                guard len >= 0, len <= maxBodyBytes else { return .invalid }
                contentLength = len
            }
        }

        let bodyStart = end.upperBound
        let available = data.count - bodyStart
        if let contentLength {
            if available < contentLength {
                return streamClosed ? .invalid : .incomplete
            }
            return .response(HTTPResponse(status: status, body: Data(data[bodyStart..<(bodyStart + contentLength)])))
        }
        if !streamClosed {
            return .incomplete
        }
        guard available <= maxBodyBytes else { return .invalid }
        return .response(HTTPResponse(status: status, body: Data(data[bodyStart..<data.endIndex])))
    }

    public static func serializeRequest(
        method: String,
        target: String,
        host: String,
        headers: [String: String],
        body: Data? = nil
    ) -> Data {
        var head = "\(method) \(target) HTTP/1.1\r\nHost: \(host)\r\nConnection: close\r\n"
        for (name, value) in headers.sorted(by: { $0.key < $1.key }) {
            head += "\(name): \(value)\r\n"
        }
        if let body {
            head += "Content-Type: application/octet-stream\r\nContent-Length: \(body.count)\r\n"
        }
        head += "\r\n"
        var out = Data(head.utf8)
        if let body { out.append(body) }
        return out
    }
}
